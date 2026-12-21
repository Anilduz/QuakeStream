using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace QuakeStream.Web.Admin;

public static class AdminAuth
{
    public const string StampClaim = "qs:stamp";

    /// <summary>Cookie login for /cms. The cookie is limited to /cms, HttpOnly, SameSite=Strict, and dies with a password change.</summary>
    public static IServiceCollection AddAdminPanel(this IServiceCollection services, IConfiguration configuration, IHostEnvironment env)
    {
        services.Configure<AdminOptions>(configuration.GetSection("Admin"));
        services.AddSingleton<AdminAccounts>();
        services.AddSingleton<RuntimeHistory>();
        services.AddSingleton<SiteDomain>();
        services.AddSingleton<Turnstile>();
        services.AddSingleton<AdminOrder>();
        services.AddHttpClient(SiteDomain.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(Turnstile.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddHostedService(sp => sp.GetRequiredService<RuntimeHistory>());
        services.AddCascadingAuthenticationState();
        services.AddAuthorization();
        // Keep the data protection keys (sign-in and antiforgery cookies) next to the database. IIS app pools
        // often run without a user profile, where keys live only in memory and every recycle signs admins out;
        // it also stops parallel test hosts from sharing one key folder.
        services.AddDataProtection();
        services.AddOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>()
            .Configure<QuakeStream.Core.Storage.QuakeDatabase, ILoggerFactory>((o, db, logs) =>
            {
                if (db.Path is { } path && Path.GetDirectoryName(path) is { Length: > 0 } dir)
                {
                    o.XmlRepository = new Microsoft.AspNetCore.DataProtection.Repositories.FileSystemXmlRepository(
                        new DirectoryInfo(Path.Combine(dir, "keys")), logs);
                }
            });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "qs.admin";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                o.Cookie.Path = "/cms";
                o.LoginPath = "/cms/giris";
                o.LogoutPath = "/cms/cikis";
                o.AccessDeniedPath = "/cms/giris";
                o.ExpireTimeSpan = TimeSpan.FromHours(8);
                o.SlidingExpiration = true;
                o.Events.OnValidatePrincipal = async ctx =>
                {
                    var accounts = ctx.HttpContext.RequestServices.GetRequiredService<AdminAccounts>();
                    if (!await accounts.IsStampValidAsync(ctx.Principal?.Identity?.Name, ctx.Principal?.FindFirstValue(StampClaim)))
                    {
                        ctx.RejectPrincipal();
                        await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    }
                };
            });
        return services;
    }
}
