using Microsoft.Extensions.DependencyInjection;

namespace Alga.telegram;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the dedicated pooled Telegram HTTP client.
    /// Its URI contains the bot token, so default request logging is removed.
    /// </summary>
    public static IHttpClientBuilder AddAlgaTelegramHttpClient(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddHttpClient(Api.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(100);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            })
            .RemoveAllLoggers();
    }
}
