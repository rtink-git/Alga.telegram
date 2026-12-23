using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Alga.telegram.Models;
using Microsoft.Extensions.Logging;

namespace Alga.telegram;

/// <summary>Client for the Telegram Bot API.</summary>
public class Api
{
    /// <summary>Name of the dedicated HTTP client. Register it without URI logging.</summary>
    public const string HttpClientName = "Alga.telegram";

    private readonly ILogger? logger;
    private readonly IHttpClientFactory httpClientFactory;
    private readonly string urlRoot;

    /// <summary>Creates a client using the named HTTP client registered in the host.</summary>
    public Api(string token, IHttpClientFactory httpClientFactory, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(httpClientFactory);

        // Tokens are part of the URI path. Reject path/query injection without logging the value.
        var separator = token.IndexOf(':');
        if (separator <= 0 ||
            separator == token.Length - 1 ||
            !token[..separator].All(char.IsAsciiDigit) ||
            !token[(separator + 1)..].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            throw new ArgumentException("Invalid Telegram bot token format.", nameof(token));
        }

        this.httpClientFactory = httpClientFactory;
        logger = loggerFactory?.CreateLogger<Api>();
        urlRoot = $"https://api.telegram.org/bot{token}";
    }

    /// <summary>Receives updates using the original short-polling behavior.</summary>
    public Task<UpdateRoot?> GetUpdatesAsync(long? offset) =>
        GetUpdatesAsync(offset, 0, CancellationToken.None);

    public Task<UpdateRoot?> GetUpdatesAsync(long? offset, CancellationToken cancellationToken) =>
        GetUpdatesAsync(offset, 0, cancellationToken);

    /// <summary>
    /// Receives updates; timeoutSeconds greater than zero enables long polling.
    /// The HTTP client timeout must be greater than timeoutSeconds.
    /// </summary>
    public async Task<UpdateRoot?> GetUpdatesAsync(
        long? offset, int timeoutSeconds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutSeconds);
        // A bounded long-poll interval leaves time for network transit and host shutdown.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeoutSeconds, 50);

        var fields = new List<KeyValuePair<string, string>>(2)
        {
            new("timeout", timeoutSeconds.ToString(CultureInfo.InvariantCulture))
        };
        if (offset is long value)
            fields.Add(new("offset", value.ToString(CultureInfo.InvariantCulture)));

        using var content = new FormUrlEncodedContent(fields);
        return await SendAsync("getUpdates", content, TelegramJsonContext.Default.UpdateRoot,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<DeleteMessageRoot?> DeleteMessageAsync(string chatId, int messageId) =>
        DeleteMessageAsync(chatId, messageId, CancellationToken.None);

    public async Task<DeleteMessageRoot?> DeleteMessageAsync(
        string chatId, int messageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(chatId))
        {
            logger?.LogWarning("Telegram deleteMessage: chat_id is required.");
            return null;
        }

        using var content = new FormUrlEncodedContent(new KeyValuePair<string, string>[]
        {
            new("chat_id", chatId),
            new("message_id", messageId.ToString(CultureInfo.InvariantCulture))
        });

        return await SendAsync("deleteMessage", content, TelegramJsonContext.Default.DeleteMessageRoot,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<SendMessageResponseRoot?> SendMessageAsync(SendM message) =>
        SendMessageAsync(message, CancellationToken.None);

    /// <summary>
    /// Sends text or media. Telegram errors are returned as ok=false;
    /// a transport or invalid response returns null. Caller cancellation is propagated.
    /// Local paths must be trusted by the application.
    /// </summary>
    public async Task<SendMessageResponseRoot?> SendMessageAsync(
        SendM message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (message is null || string.IsNullOrWhiteSpace(message.chat))
        {
            logger?.LogWarning("Telegram send: message and chat_id are required.");
            return null;
        }

        try
        {
            var hasFile = !string.IsNullOrWhiteSpace(message.file_url);
            var hasFileId = !string.IsNullOrWhiteSpace(message.file_id);
            if (hasFile && hasFileId)
            {
                logger?.LogWarning("Telegram send: specify either file_url or file_id, not both.");
                return null;
            }

            var fields = CreateCommonFields(message);
            if (!hasFile && !hasFileId)
            {
                if (string.IsNullOrEmpty(message.text))
                {
                    logger?.LogWarning("Telegram sendMessage: text is required.");
                    return null;
                }

                fields.Add(new("text", message.text));
                // Current Bot API representation of the previous disable_web_page_preview=true.
                fields.Add(new("link_preview_options", """{"is_disabled":true}"""));
                AddParseMode(fields, message.parse_mode);

                using var content = new FormUrlEncodedContent(fields);
                return await SendAsync("sendMessage", content,
                    TelegramJsonContext.Default.SendMessageResponseRoot, cancellationToken).ConfigureAwait(false);
            }

            return await SendMediaAsync(message, fields, hasFileId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or JsonException)
        {
            // Exception messages may contain a local path, a signed URL or user message content.
            logger?.LogWarning("Telegram send: could not prepare message ({ErrorType}).", ex.GetType().Name);
            return null;
        }
    }

    private static List<KeyValuePair<string, string>> CreateCommonFields(SendM message)
    {
        var result = new List<KeyValuePair<string, string>>(6)
        {
            new("chat_id", message.chat!)
        };

        if (message.reply_to_msg_id is int replyId)
        {
            var reply = new ReplyParameters { message_id = replyId };
            result.Add(new("reply_parameters",
                JsonSerializer.Serialize(reply, TelegramJsonContext.Default.ReplyParameters)));
        }

        if (message.reply_markup is not null)
        {
            result.Add(new("reply_markup",
                JsonSerializer.Serialize(message.reply_markup, TelegramJsonContext.Default.ReplyMarkup)));
        }

        return result;
    }

    private static void AddParseMode(List<KeyValuePair<string, string>> fields, string? parseMode)
    {
        // SendM defaults to HTML. An explicit null or empty string requests plain text.
        if (!string.IsNullOrWhiteSpace(parseMode))
            fields.Add(new("parse_mode", parseMode));
    }

    private async Task<SendMessageResponseRoot?> SendMediaAsync(
        SendM message, List<KeyValuePair<string, string>> fields,
        bool hasFileId, CancellationToken cancellationToken)
    {
        var source = hasFileId ? message.file_id! : message.file_url!;
        Uri? uri = null;
        var isRemote = !hasFileId &&
            Uri.TryCreate(source, UriKind.Absolute, out uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

        if (!hasFileId && !isRemote && source.Contains("://", StringComparison.Ordinal))
        {
            logger?.LogWarning("Telegram send: unsupported media URL scheme.");
            return null;
        }

        if (isRemote && !string.IsNullOrEmpty(uri!.UserInfo))
        {
            logger?.LogWarning("Telegram send: embedded URL credentials are not supported.");
            return null;
        }

        // For HTTP URLs infer the extension from the path, not the query or fragment.
        var fileType = string.IsNullOrWhiteSpace(message.file_type)
            ? hasFileId ? null : InferMediaType(isRemote ? uri!.AbsolutePath : source)
            : message.file_type.Trim().ToLowerInvariant();

        var method = fileType switch
        {
            "photo" => "sendPhoto",
            "video" => "sendVideo",
            "audio" => "sendAudio",
            "document" => "sendDocument",
            _ => null
        };

        if (method is null)
        {
            logger?.LogWarning("Telegram send: unsupported or missing file_type.");
            return null;
        }

        if (!string.IsNullOrEmpty(message.text))
        {
            fields.Add(new("caption", message.text));
            AddParseMode(fields, message.parse_mode);
        }

        if (isRemote || hasFileId)
        {
            // Telegram fetches URLs itself. No HTTP download on the application server;
            // file IDs reuse an upload already held by Telegram.
            fields.Add(new(fileType!, source));
            using var content = new FormUrlEncodedContent(fields);
            return await SendAsync(method, content, TelegramJsonContext.Default.SendMessageResponseRoot,
                cancellationToken).ConfigureAwait(false);
        }

        // Only trusted, local filesystem paths may reach here.
        using var file = new FileStream(
            source, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 64 * 1024, options: FileOptions.Asynchronous | FileOptions.SequentialScan);

        // Current limits of the hosted Bot API for multipart uploads.
        var maxBytes = fileType == "photo" ? 10L * 1024 * 1024 : 50L * 1024 * 1024;
        if (file.Length == 0 || file.Length > maxBytes)
        {
            logger?.LogWarning("Telegram send: local media is empty or exceeds the upload size limit.");
            return null;
        }

        using var form = new MultipartFormDataContent();
        foreach (var field in fields)
            form.Add(new StringContent(field.Value), field.Key);

        using var streamContent = new StreamContent(file);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(streamContent, fileType!, Path.GetFileName(source));

        return await SendAsync(method, form, TelegramJsonContext.Default.SendMessageResponseRoot,
            cancellationToken).ConfigureAwait(false);
    }

    private static string? InferMediaType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" => "photo",
            ".mp4" => "video",
            ".mp3" or ".m4a" => "audio",
            ".pdf" or ".zip" or ".wav" => "document",
            _ => null
        };

    private static bool HasSuccessResult(ApiResponse response) => response switch
    {
        SendMessageResponseRoot send => send.result is not null,
        UpdateRoot updates => updates.result is not null,
        DeleteMessageRoot delete => delete.result,
        _ => false
    };

    private async Task<T?> SendAsync<T>(
        string method, HttpContent content, JsonTypeInfo<T> responseType,
        CancellationToken cancellationToken) where T : ApiResponse
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Create a lightweight HttpClient per operation: IHttpClientFactory pools handlers
            // and can rotate them even if this Api instance is a singleton.
            using var client = httpClientFactory.CreateClient(HttpClientName);

            // Telegram responses are small. Bound buffering (including long-poll updates).
            client.MaxResponseContentBufferSize = 8L * 1024 * 1024;

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{urlRoot}/{method}")
            {
                Content = content
            };

            // ResponseContentRead keeps the configured HTTP timeout applicable to the body too.
            using var response = await client.SendAsync(
                request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var result = await JsonSerializer.DeserializeAsync(stream, responseType, cancellationToken).ConfigureAwait(false);

            if (result is null || (result.ok && (!response.IsSuccessStatusCode || !HasSuccessResult(result))))
            {
                logger?.LogWarning("Telegram {Method}: invalid API response (HTTP {StatusCode}).",
                    method, (int)response.StatusCode);
                return null;
            }

            if (!response.IsSuccessStatusCode || !result.ok)
            {
                // Never write the URL, token, body, description or exception message to logs.
                logger?.LogWarning(
                    "Telegram {Method} failed: HTTP {StatusCode}, API error {ErrorCode}, retry_after {RetryAfter}.",
                    method, (int)response.StatusCode, result.error_code, result.parameters?.retry_after);
            }

            // In particular, preserve Telegram's 429 response parameters for the caller.
            // Do not automatically retry: a send can have succeeded before a timeout.
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger?.LogWarning("Telegram {Method}: HTTP request timed out or was canceled internally.", method);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
            or InvalidOperationException or NotSupportedException)
        {
            logger?.LogWarning("Telegram {Method}: request or response failed ({ErrorType}).",
                method, ex.GetType().Name);
            return null;
        }
    }
}
