using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Web.Services.Mail;

namespace QuakeStream.Web.Tests;

public sealed class ReleaseNotifierTests : IClassFixture<ReleaseNotifierTests.Factory>
{
    private readonly Factory _factory;

    public ReleaseNotifierTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-release-").FullName;
        public FakeMailSender Mail { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.RemoveAll<IMailSender>();
                    services.AddSingleton<IMailSender>(Mail);
                });

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task New_build_is_mailed_once_and_only_when_mail_is_set_up()
    {
        _ = _factory.CreateClient();
        var notifier = _factory.Services.GetRequiredService<ReleaseNotifier>();

        // No SMTP settings or admin address yet: nothing is sent and nothing is recorded.
        Assert.False(await notifier.NotifyAsync());

        var store = _factory.Services.GetRequiredService<MailSettingsStore>();
        await store.SaveAsync(new MailSettings { Host = "smtp.example.org", FromAddress = "bildirim@example.org", AdminAddress = "yonetim@example.org" });

        Assert.True(await notifier.NotifyAsync());
        var mail = Assert.Single(_factory.Mail.Sent);
        Assert.Equal("yonetim@example.org", mail.To);
        Assert.Contains("yeni sürüm yayında", mail.Subject);
        Assert.Contains("https://deprem.example.org", mail.Text);

        // The same build is not reported again (for example after an app pool recycle).
        Assert.False(await notifier.NotifyAsync());
        Assert.Single(_factory.Mail.Sent);
    }

    [Fact]
    public void Data_protection_keys_live_next_to_the_database()
    {
        _ = _factory.CreateClient();
        var options = _factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>>().Value;
        Assert.IsType<Microsoft.AspNetCore.DataProtection.Repositories.FileSystemXmlRepository>(options.XmlRepository);
    }

    [Fact]
    public async Task Runtime_history_records_deploys_restarts_and_downtime()
    {
        _ = _factory.CreateClient();
        var history = _factory.Services.GetRequiredService<QuakeStream.Web.Admin.RuntimeHistory>();

        await history.RecordStartAsync();
        var first = Assert.Single(history.Starts);
        Assert.True(first.NewBuild);
        Assert.Null(first.Down);
        Assert.Equal(history.StartedAt, history.DeployedAt);

        // A clean shutdown, then the same build starts again (an app pool recycle).
        await history.HeartbeatAsync(stopping: true);
        await history.RecordStartAsync();
        Assert.Equal(2, history.Starts.Count);
        var again = history.Starts[0];
        Assert.False(again.NewBuild);
        Assert.True(again.CleanStop);
        Assert.NotNull(again.Down);
        Assert.Equal("2 gün 3 sa", QuakeStream.Web.Admin.RuntimeHistory.Format(TimeSpan.FromHours(51)));
    }
}
