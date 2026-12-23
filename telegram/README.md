# Alga.telegram 3.0.0

A small Telegram Bot API client for .NET 9 and newer applications.
Supports text and media messages, replies, keyboards, message deletion and polling updates.
JSON serialization uses source-generated metadata so the client does not depend on reflection-based serialization (important for trimmed / Native AOT applications).

## Registration

Use the dedicated HTTP client registration in the host, including existing ASP.NET Core projects:

```csharp
using Alga.telegram;

builder.Services.AddAlgaTelegramHttpClient();
```

It configures a pooled named HTTP client with a 100-second timeout, no automatic redirects, no cookies and no default HTTP request loggers. The library uses this name for all Telegram requests, obtaining and disposing a factory-created client per operation; the underlying handlers are pooled.

**Security:** Telegram bot tokens are part of the HTTP URL path. Merely redacting URL query strings is insufficient. Do not log Telegram request URIs, response bodies, exception messages or sensitive media URLs in your host's additional logging, proxies, tracing or telemetry. The registration above removes the default HttpClientFactory loggers for this client, not all possible external diagnostics. If an existing token was logged, restrict access to those logs and rotate the token with BotFather.

Store the token in configuration / secrets, not source code. The constructor remains the same:

```csharp
var bot = new Api(token, httpClientFactory, loggerFactory);
```

If you already configure an unnamed HTTP client, move any Telegram-specific settings to the dedicated client. To customize, use the IHttpClientBuilder returned by AddAlgaTelegramHttpClient(). Avoid automatic retry policies for message sends (a timeout does not prove a message was not delivered).

## Send text

```csharp
var response = await bot.SendMessageAsync(new Alga.telegram.Models.SendM
{
    chat = chatId,
    text = "<b>New MOONA order</b>",
    parse_mode = "HTML"
}, cancellationToken);

if (response?.ok == true)
{
    int? messageId = response.result?.message_id;
}
else if (response?.error_code == 429)
{
    // The caller can schedule a retry after this delay.
    var retryAfter = response.parameters?.retry_after;
}
```

HTML remains the default; use `parse_mode = null` or `""` for plain text. Encode dynamic values in HTML with, for example, `System.Net.WebUtility.HtmlEncode(value)`. Message text is not automatically HTML-escaped, because valid markup must be preserved. Link previews are disabled by default, as before.

## Media

```csharp
// Public URL. Telegram itself retrieves the file.
await bot.SendMessageAsync(new Alga.telegram.Models.SendM
{
    chat = chatId,
    file_url = "https://cdn.example.org/image.jpg?version=2",
    text = "Photo",
    reply_to_msg_id = 42
}, cancellationToken);

// Trusted local file. Streamed to Telegram without loading the file into a byte array.
await bot.SendMessageAsync(new Alga.telegram.Models.SendM
{
    chat = chatId,
    file_url = "/var/reports/report.pdf",
    file_type = "document",
    text = "Report"
}, cancellationToken);

// Reuse an existing Telegram file without uploading it again.
await bot.SendMessageAsync(new Alga.telegram.Models.SendM
{
    chat = chatId,
    file_id = previouslyReturnedFileId,
    file_type = "photo"
}, cancellationToken);
```

Supported explicit types: `photo`, `video`, `audio`, `document`.
If omitted, the type is inferred from the extension:
- JPG/JPEG/PNG → photo
- MP4 → video
- MP3/M4A → audio
- PDF/ZIP/WAV → document

For URLs without an extension, pass an explicit type. `file_id` always requires an explicit type; do not supply `file_id` and `file_url` together.

Remote HTTP(S) URLs are passed directly to Telegram; the application no longer downloads them. They must be reachable by Telegram and satisfy its URL-fetch restrictions, which differ from multipart-upload restrictions (including size and document types). A private/internal URL or an unsupported URL file may need to be prepared as a trusted local file by the calling application before sending. No automatic fallback downloads remote files on your server. Prefer HTTPS for public media.

**Never pass untrusted user-provided local paths to this library.** Resolve and validate the path in your application against the intended directory first, including symlinks, or prevent local paths altogether at the public API boundary. Files are sent with the permissions of the application process. The local file preflight rejects empty files and files larger than approximately 10 MiB for photos or 50 MiB for other uploads. Telegram may impose further restrictions on dimensions, formats, size and file contents.

## Polling

The existing `GetUpdatesAsync(offset)` method retains short polling. For a background worker, use cancellable long polling instead:

```csharp
long? offset = null; // Restore a persisted offset if your worker has one.

while (!stoppingToken.IsCancellationRequested)
{
    var updates = await bot.GetUpdatesAsync(offset, 25, stoppingToken);
    if (updates?.ok != true || updates.result is null)
    {
        var seconds = Math.Max(1, updates?.parameters?.retry_after ?? 3);
        await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
        continue;
    }

    foreach (var update in updates.result)
    {
        // Process the update (including deliberately ignored types).
        // Advance the offset only after successful processing.
        // Persist it as appropriate for your worker's delivery semantics.
        if (update.update_id is long id)
            offset = id + 1;
    }
}
```

Use one polling loop per bot; polling conflicts with an active webhook. The long-poll timeout can be set to 0–50 seconds and must be shorter than the configured HTTP timeout. Avoid doing immediate retry loops on transport or API failures. Cancellation requested by the caller propagates as OperationCanceledException, allowing a hosted service to stop promptly.

The three public methods retain their original overloads:
- `GetUpdatesAsync(long? offset)`
- `SendMessageAsync(SendM message)`
- `DeleteMessageAsync(string chatId, int messageId)`

CancellationToken overloads are available for all three.

## Response contract

- Valid Telegram success: response with `ok == true`.
- Valid Telegram failure, including HTTP 400/403/429: response with `ok == false`, `error_code`, `description`, and optional `parameters.retry_after` / `parameters.migrate_to_chat_id`.
- Transport error, HTTP timeout, malformed/non-Telegram response or invalid message preparation: `null`.
- Caller cancellation: OperationCanceledException.

Check `response?.ok == true`; checking only for a non-null result is not sufficient. Do not automatically resend messages after an ambiguous network failure: the first request may have reached Telegram. Responses are bounded to 8 MiB in this client.

The Update models support ordinary messages, edited messages, channel posts and basic callback queries. They are not a complete schema for every Telegram update type.

## Migration from 2.0.5

- Register `AddAlgaTelegramHttpClient()` in the host so default HTTP logs do not expose the bot token. All Telegram requests now use the named factory client.
- HTTP error envelopes are returned consistently rather than discarded for delete / update / upload.
- Explicit null or empty `parse_mode` means plain text instead of being overwritten with HTML.
- Public media URLs are sent directly to Telegram instead of fetched from the application server. Private media may require local-file preparation.
- The previously ignored `file_type` is now honored and validated. WAV is inferred as document rather than audio.
- `file_size` in Audio, Video and PhotoSize is now `long` instead of `int`; rebuild consumers and widen variables accordingly.
- The token format is validated at construction.
- Models use source-generated JSON metadata. Hosts that deserialize webhook updates can also use `TelegramJsonContext.Default.UpdateResult`.
- The target framework remains net9.0 for compatibility with existing projects. A net10.0 application can reference it. The major version reflects the behavioral and numeric-type changes.

## Build and offline regression tests

```sh
dotnet build telegram.csproj -c Release
dotnet run --project tests/telegram.Tests.csproj -c Release
dotnet pack telegram.csproj -c Release
```

The dependency-free test runner uses a fake HTTP message handler and disables reflection-based JSON serialization. It covers encoding, default HTML/plain text, keyboard fields, file URLs, multipart streams, file IDs, Telegram error envelopes, rate limits, malformed responses, cancellation, polling, large file sizes, and log sanitization. It does not send real Telegram messages.

For Native AOT validation, run the suite using a matching SDK/runtime and Native AOT toolchain:

```sh
dotnet publish tests/telegram.Tests.csproj -c Release -r linux-x64 -p:PublishAot=true
./tests/bin/Release/net9.0/linux-x64/publish/telegram.Tests
```

This version was reviewed statically in an environment without a .NET SDK. The build, test runner and Native AOT publish must be run in your development environment before release.

## References

- Telegram Bot API: https://core.telegram.org/bots/api
- Bot API changelog: https://core.telegram.org/bots/api-changelog
- .NET HTTP client factory: https://learn.microsoft.com/dotnet/core/extensions/httpclient-factory
- Remove default HTTP loggers: https://learn.microsoft.com/dotnet/api/microsoft.extensions.dependencyinjection.httpclientbuilderextensions.removeallloggers
- JSON source generation: https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/reflection-vs-source-generation
