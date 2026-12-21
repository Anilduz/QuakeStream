namespace QuakeStream.Web.Services.Mail;

public static class MailServiceCollectionExtensions
{
    /// <summary>SMTP sender, e-mail alert subscriptions and the source outage monitor.</summary>
    public static IServiceCollection AddMailAlerts(this IServiceCollection services)
    {
        services.AddSingleton<MailSettingsStore>();
        services.AddSingleton<IMailSender, SmtpMailSender>();
        services.AddSingleton<EmailAlertStore>();
        services.AddSingleton<SubscribeLimiter>();
        services.AddSingleton<EmailAlertDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailAlertDispatcher>());
        services.AddSingleton<SourceOutageMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<SourceOutageMonitor>());
        services.AddSingleton<ReleaseNotifier>();
        services.AddHostedService(sp => sp.GetRequiredService<ReleaseNotifier>());
        return services;
    }

    public static async Task LoadMailAlertsAsync(this IServiceProvider services)
    {
        await services.GetRequiredService<MailSettingsStore>().LoadAsync();
        await services.GetRequiredService<EmailAlertStore>().LoadAsync();
    }
}
