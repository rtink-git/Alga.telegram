using System.Net;
using System.Text;
using System.Text.Json;
using Alga.telegram;
using Alga.telegram.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

const string token = "123456:Test_Token-NotReal";
const string success = """{"ok":true,"result":{"message_id":42,"chat":{"id":-1001234567890},"date":1}}""";

var cases = new (string Name, Func<Task> Run)[]
{
    ("Text, encoding, HTML and keyboard", TextAsync),
    ("Plain text does not mutate the DTO", PlainTextAsync),
    ("Remote media URL and reply", RemoteAsync),
    ("File ID reuse", FileIdAsync),
    ("Streamed multipart upload", MultipartAsync),
    ("Oversized local media rejected", OversizedAsync),
    ("Rate limit and sanitized logging", RateLimitAsync),
    ("Delete error response", DeleteErrorAsync),
    ("Long polling and update DTOs", UpdatesAsync),
    ("Empty offset and empty result", EmptyUpdatesAsync),
    ("Invalid responses", InvalidResponsesAsync),
    ("Transport failure and sanitized logging", TransportErrorAsync),
    ("Caller cancellation", CancelAsync),
    ("Invalid media source", InvalidInputAsync),
    ("Named DI client suppresses HTTP loggers", ClientRegistrationAsync)
};

var failures = 0;
foreach (var test in cases)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Name}: {ex}");
    }
}
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed.");
return failures == 0 ? 0 : 1;

async Task TextAsync()
{
    const string text = "<b>MOONA</b> &amp; + Привет 你好\nhttps://example.org/?x=1&y=2";
    var factory = new FakeFactory(async (request, ct) =>
    {
        CheckRequest(request, "sendMessage");
        var fields = await FieldsAsync(request, ct);
        Equal(text, fields["text"]);
        Equal("@moona", fields["chat_id"]);
        Equal("HTML", fields["parse_mode"]);
        using var link = JsonDocument.Parse(fields["link_preview_options"]);
        Check(link.RootElement.GetProperty("is_disabled").GetBoolean());
        using var keyboard = JsonDocument.Parse(fields["reply_markup"]);
        var button = keyboard.RootElement.GetProperty("keyboard")[0][0];
        Equal("Open", button.GetProperty("text").GetString());
        Check(!button.TryGetProperty("Text", out _));
        Check(!button.TryGetProperty("web_app", out _));
        return Json(success);
    });
    var result = await new Api(token, factory).SendMessageAsync(new SendM
    {
        chat = "@moona",
        text = text,
        reply_markup = new ReplyMarkup
        {
            keyboard = new() { new() { new KeyboardButton { Text = "Open" } } }
        }
    });
    Check(result is { ok: true, result.message_id: 42 });
    Equal(1, factory.Calls);
}

async Task PlainTextAsync()
{
    var message = new SendM { chat = "123", text = "A < B & C", parse_mode = null };
    var factory = new FakeFactory(async (request, ct) =>
    {
        var fields = await FieldsAsync(request, ct);
        Equal(message.text, fields["text"]);
        Check(!fields.ContainsKey("parse_mode"));
        return Json(success);
    });
    var api = new Api(token, factory);
    Check((await api.SendMessageAsync(message))?.ok == true);
    Check((await api.SendMessageAsync(message))?.ok == true);
    Equal<string?>(null, message.parse_mode);
    Equal(2, factory.Calls);
}

async Task RemoteAsync()
{
    const string url = "https://cdn.example.org/test.JPG?x=1&signature=abc%2B";
    var factory = new FakeFactory(async (request, ct) =>
    {
        CheckRequest(request, "sendPhoto");
        var fields = await FieldsAsync(request, ct);
        Equal(url, fields["photo"]);
        Equal("caption", fields["caption"]);
        using var reply = JsonDocument.Parse(fields["reply_parameters"]);
        Equal(19, reply.RootElement.GetProperty("message_id").GetInt32());
        using var markup = JsonDocument.Parse(fields["reply_markup"]);
        var button = markup.RootElement.GetProperty("inline_keyboard")[0][0];
        Equal("open:42", button.GetProperty("callback_data").GetString());
        Check(!button.TryGetProperty("url", out _));
        return Json(success);
    });
    var result = await new Api(token, factory).SendMessageAsync(new SendM
    {
        chat = "123", file_url = url, text = "caption", reply_to_msg_id = 19,
        reply_markup = new ReplyMarkup
        {
            inline_keyboard = new() { new() { new InlineKeyboardButton { text = "Open", callback_data = "open:42" } } }
        }
    });
    Check(result is { ok: true, result.message_id: 42 });
    Equal(1, factory.Calls);
}

async Task FileIdAsync()
{
    var factory = new FakeFactory(async (request, ct) =>
    {
        CheckRequest(request, "sendDocument");
        var fields = await FieldsAsync(request, ct);
        Equal("FILE_ID", fields["document"]);
        return Json(success);
    });
    Check((await new Api(token, factory).SendMessageAsync(new SendM
    {
        chat = "123", file_id = "FILE_ID", file_type = "document"
    }))?.ok == true);
}

async Task MultipartAsync()
{
    var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.bin");
    try
    {
        await File.WriteAllBytesAsync(path, new byte[] { 1, 2, 3, 4 });
        var factory = new FakeFactory(async (request, ct) =>
        {
            CheckRequest(request, "sendPhoto");
            Check(request.Content is MultipartFormDataContent);
            var form = (MultipartFormDataContent)request.Content!;
            var parts = form.ToDictionary(p => p.Headers.ContentDisposition!.Name!.Trim('"'));
            Check(parts["photo"] is StreamContent);
            Equal(Path.GetFileName(path), parts["photo"].Headers.ContentDisposition!.FileName!.Trim('"'));
            Check((await parts["photo"].ReadAsByteArrayAsync(ct)).SequenceEqual(new byte[] { 1, 2, 3, 4 }));
            Equal("-1001234567890", await parts["chat_id"].ReadAsStringAsync(ct));
            Equal("photo caption", await parts["caption"].ReadAsStringAsync(ct));
            using var reply = JsonDocument.Parse(await parts["reply_parameters"].ReadAsStringAsync(ct));
            Equal(9, reply.RootElement.GetProperty("message_id").GetInt32());
            return Json(success);
        });
        Check((await new Api(token, factory).SendMessageAsync(new SendM
        {
            chat = "-1001234567890", file_url = path, file_type = "photo", text = "photo caption", reply_to_msg_id = 9
        }))?.ok == true);
        using var reopened = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
    finally
    {
        File.Delete(path);
    }
}

async Task OversizedAsync()
{
    var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jpg");
    try
    {
        using (var file = File.Create(path))
            file.SetLength(10L * 1024 * 1024 + 1);
        var factory = new FakeFactory((_, _) => throw new Exception("Unexpected HTTP call"));
        var result = await new Api(token, factory).SendMessageAsync(new SendM { chat = "123", file_url = path });
        Check(result is null);
        Equal(0, factory.Calls);
    }
    finally
    {
        File.Delete(path);
    }
}

async Task RateLimitAsync()
{
    var factory = new FakeFactory((_, _) => Task.FromResult(Json(
        """{"ok":false,"error_code":429,"description":"Secret TOKEN","parameters":{"retry_after":7}}""".Replace("TOKEN", token, StringComparison.Ordinal),
        HttpStatusCode.TooManyRequests)));
    using var logs = new CaptureLoggerFactory();
    var result = await new Api(token, factory, logs).SendMessageAsync(new SendM { chat = "123", text = "order" });
    Check(result is { ok: false, error_code: 429, parameters.retry_after: 7 });
    Equal(1, factory.Calls);
    Check(logs.Messages.Any(s => s.Contains("429") && s.Contains("7")));
    Check(!logs.Messages.Any(s => s.Contains(token) || s.Contains("Secret")));
}

async Task DeleteErrorAsync()
{
    var factory = new FakeFactory(async (request, ct) =>
    {
        CheckRequest(request, "deleteMessage");
        var fields = await FieldsAsync(request, ct);
        Equal("@moona", fields["chat_id"]);
        Equal("42", fields["message_id"]);
        return Json("""{"ok":false,"error_code":400,"description":"message not found"}""", HttpStatusCode.BadRequest);
    });
    var result = await new Api(token, factory).DeleteMessageAsync("@moona", 42);
    Check(result is { ok: false, error_code: 400, description: "message not found" });
}

async Task UpdatesAsync()
{
    var factory = new FakeFactory(async (request, ct) =>
    {
        CheckRequest(request, "getUpdates");
        var fields = await FieldsAsync(request, ct);
        Equal("42", fields["offset"]);
        Equal("25", fields["timeout"]);
        return Json("""
            {"ok":true,"result":[{"update_id":42,"callback_query":{"id":"callback","data":"test"}},
            {"update_id":43,"channel_post":{"message_id":12,"video":{"file_size":3000000000}}},
            {"update_id":44,"message":{"new_chat_members":[{"id":123,"first_name":"New"}]}}]}
            """);
    });
    var result = await new Api(token, factory).GetUpdatesAsync(42, 25);
    Check(result is { ok: true, result.Count: 3 });
    Equal("test", result!.result![0].callback_query!.data);
    Equal(3000000000L, result.result[1].channel_post!.video!.file_size);
    Equal("New", result.result[2].message!.new_chat_members![0].first_name);
}

async Task EmptyUpdatesAsync()
{
    var factory = new FakeFactory(async (request, ct) =>
    {
        CheckRequest(request, "getUpdates");
        var fields = await FieldsAsync(request, ct);
        Check(!fields.ContainsKey("offset"));
        Equal("0", fields["timeout"]);
        return Json("""{"ok":true,"result":[]}""");
    });
    Check((await new Api(token, factory).GetUpdatesAsync(null)) is { ok: true, result.Count: 0 });
}

async Task InvalidResponsesAsync()
{
    foreach (var body in new[] { "<html>bad gateway</html>", "{}", """{"ok":true}""", "null" })
    {
        var factory = new FakeFactory((_, _) => Task.FromResult(Json(body)));
        Check(await new Api(token, factory).SendMessageAsync(new SendM { chat = "123", text = "test" }) is null);
    }

    var errorFactory = new FakeFactory((_, _) => Task.FromResult(Json(success, HttpStatusCode.BadGateway)));
    Check(await new Api(token, errorFactory).SendMessageAsync(new SendM { chat = "123", text = "test" }) is null);
}

async Task TransportErrorAsync()
{
    var factory = new FakeFactory((_, _) => throw new HttpRequestException($"Do not log {token}"));
    using var logs = new CaptureLoggerFactory();
    Check(await new Api(token, factory, logs).SendMessageAsync(new SendM { chat = "123", text = "test" }) is null);
    Equal(1, factory.Calls);
    Check(logs.Messages.Any(s => s.Contains("HttpRequestException")));
    Check(!logs.Messages.Any(s => s.Contains(token)));
}

async Task CancelAsync()
{
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var factory = new FakeFactory(async (_, ct) =>
    {
        started.SetResult();
        await Task.Delay(Timeout.Infinite, ct);
        return Json(success);
    });
    var api = new Api(token, factory);
    using var cts = new CancellationTokenSource();
    var running = api.GetUpdatesAsync(1, 25, cts.Token);
    await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
    cts.Cancel();
    await ThrowsAsync<OperationCanceledException>(() => running);
    await ThrowsAsync<OperationCanceledException>(() => api.SendMessageAsync(new SendM { chat = "123", text = "test" }, cts.Token));
    Equal(1, factory.Calls);
}

async Task InvalidInputAsync()
{
    var factory = new FakeFactory((_, _) => throw new Exception("Unexpected HTTP call"));
    var api = new Api(token, factory);
    Check(await api.SendMessageAsync(new SendM { chat = "123", file_url = "ftp://example.org/photo.jpg" }) is null);
    Check(await api.SendMessageAsync(new SendM { chat = "123", file_id = "ID" }) is null);
    Check(await api.SendMessageAsync(new SendM { chat = "123", file_url = "https://example.org/a.jpg", file_id = "ID" }) is null);
    Check(await api.SendMessageAsync(new SendM { text = "test" }) is null);
    Equal(0, factory.Calls);
}

async Task ClientRegistrationAsync()
{
    var messages = new List<string>();
    var services = new ServiceCollection();
    services.AddLogging(builder => builder.AddProvider(new CaptureProvider(messages)).SetMinimumLevel(LogLevel.Trace));
    services.AddAlgaTelegramHttpClient().ConfigurePrimaryHttpMessageHandler(
        () => new FakeHandler((_, _) => Task.FromResult(Json(success))));
    using var provider = services.BuildServiceProvider();
    var factory = provider.GetRequiredService<IHttpClientFactory>();
    var api = new Api(token, factory, provider.GetRequiredService<ILoggerFactory>());
    Check((await api.SendMessageAsync(new SendM { chat = "123", text = "test" }))?.ok == true);
    Check(!messages.Any(s => s.Contains(token)));
    using var client = factory.CreateClient(Api.HttpClientName);
    Equal(TimeSpan.FromSeconds(100), client.Timeout);
}

void CheckRequest(HttpRequestMessage request, string method)
{
    Equal(HttpMethod.Post, request.Method);
    Equal("api.telegram.org", request.RequestUri!.Host);
    Equal($"/bot{token}/{method}", request.RequestUri.AbsolutePath);
    Equal("", request.RequestUri.Query);
}

static async Task<Dictionary<string, string>> FieldsAsync(HttpRequestMessage request, CancellationToken ct)
{
    Check(request.Content is FormUrlEncodedContent);
    var raw = await request.Content!.ReadAsStringAsync(ct);
    return raw.Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2))
        .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
}

static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
    new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

static void Check(bool condition)
{
    if (!condition) throw new Exception("Assertion failed.");
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected: {expected}; actual: {actual}");
}

static async Task ThrowsAsync<T>(Func<Task> action) where T : Exception
{
    try
    {
        await action();
    }
    catch (T)
    {
        return;
    }
    throw new Exception($"Expected {typeof(T).Name}.");
}

sealed class FakeFactory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : IHttpClientFactory
{
    public int Calls { get; private set; }

    public HttpClient CreateClient(string name)
    {
        if (name != Api.HttpClientName) throw new Exception("Unexpected HTTP client name.");
        Calls++;
        return new HttpClient(new FakeHandler(handler));
    }
}

sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        handler(request, cancellationToken);
}

sealed class CaptureLoggerFactory : ILoggerFactory
{
    public List<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new CaptureLogger(Messages);
    public void AddProvider(ILoggerProvider provider) { }
    public void Dispose() { }
}

sealed class CaptureProvider(List<string> messages) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new CaptureLogger(messages);
    public void Dispose() { }
}

sealed class CaptureLogger(List<string> messages) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => messages.Add(formatter(state, exception));
}
