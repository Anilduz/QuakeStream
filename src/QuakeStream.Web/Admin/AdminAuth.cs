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
        services.AddCascadingAuthenticationState();
        services.AddAuthorization();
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
