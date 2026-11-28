using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using MopBoss.Server.Configuration;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

/// <summary>Wires up Command Center authentication, authorisation, CSRF protection and key storage.</summary>
public static class AdminSetup
{
    public const string AntiforgeryHeader = "X-MB-CSRF";
    public const string AuthRateLimitPolicy = "admin-auth";
    public const int AuthPermitLimit = 10;
    public static readonly TimeSpan AuthWindow = TimeSpan.FromMinutes(5);

    /// <summary>Cookie names. "__Host-" (Secure, path /, no domain) everywhere except local development over http://localhost.</summary>
    public static string CookieName(IHostEnvironment env, string name) => env.IsDevelopment() ? $"mb-{name}" : $"__Host-mb-{name}";

    public static void AddCommandCenter(this WebApplicationBuilder builder, KeyProtectionOptions keys, SmtpOptions smtp)
    {
        var services = builder.Services;
        var env = builder.Environment;
        var admin = builder.Configuration.GetSection(AdminOptions.Section).Get<AdminOptions>() ?? new AdminOptions();
        services.Configure<AdminOptions>(builder.Configuration.GetSection(AdminOptions.Section));
        services.AddHttpContextAccessor();

        services.AddIdentity<AdminUser, AdminRole>(o =>
            {
                // Length over composition rules (NIST 800-63B). Identity's PBKDF2 hasher is used as is.
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 4;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.Lockout.AllowedForNewUsers = true;
                o.User.RequireUniqueEmail = true;
                o.SignIn.RequireConfirmedEmail = true;
            })
            .AddEntityFrameworkStores<MopBossDbContext>()
            .AddDefaultTokenProviders();

        // Setup and reset links: short-lived; single use because using one changes the security stamp.
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(admin.LinkLifetimeMinutes));

        services.Configure<SecurityStampValidatorOptions>(o =>
        {
            o.ValidationInterval = TimeSpan.FromMinutes(1);
            // Keep the session id and the "signed in with a second step" marker when the
            // principal is rebuilt after a stamp check; otherwise MFA would silently drop.
            o.OnRefreshingPrincipal = ctx =>
            {
                var identity = ctx.NewPrincipal?.Identity as ClaimsIdentity;
                if (identity is null || ctx.CurrentPrincipal is null) return Task.CompletedTask;
                foreach (var type in new[] { AdminClaims.SessionId, AdminClaims.AuthMethod })
                    foreach (var claim in ctx.CurrentPrincipal.FindAll(type))
                        if (!identity.HasClaim(type, claim.Value)) identity.AddClaim(new Claim(type, claim.Value));
                return Task.CompletedTask;
            };
        });

        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = CookieName(env, "admin");
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.Path = "/";
            o.ExpireTimeSpan = TimeSpan.FromMinutes(admin.IdleTimeoutMinutes);
            o.SlidingExpiration = true;
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            o.Events.OnSigningIn = async ctx =>
            {
                // Every new sign-in gets its own device session.
                if (ctx.Principal?.Identity is not ClaimsIdentity identity || identity.HasClaim(c => c.Type == AdminClaims.SessionId)) return;
                if (!Guid.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)) return;
                var session = await ctx.HttpContext.RequestServices.GetRequiredService<AdminSessions>().StartAsync(userId, ctx.HttpContext);
                identity.AddClaim(new Claim(AdminClaims.SessionId, session.Id.ToString()));
            };
            o.Events.OnValidatePrincipal = async ctx =>
            {
                await SecurityStampValidator.ValidatePrincipalAsync(ctx);
                if (ctx.Principal?.Identity?.IsAuthenticated != true) return;
                var sessions = ctx.HttpContext.RequestServices.GetRequiredService<AdminSessions>();
                if (!await sessions.IsValidAsync(ctx.Principal))
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                }
            };
        });
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, o =>
        {
            o.Cookie.Name = CookieName(env, "2fa");
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });
        foreach (var scheme in new[] { IdentityConstants.ExternalScheme, IdentityConstants.TwoFactorRememberMeScheme })
            services.Configure<CookieAuthenticationOptions>(scheme, o =>
            {
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Strict;
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicies.AnySignIn, p => p.RequireAuthenticatedUser())
            .AddPolicy(AdminPolicies.Mfa, p => p.RequireAuthenticatedUser().RequireClaim(AdminClaims.AuthMethod, AdminClaims.MfaMethod));
        services.AddAuthorization(o =>
        {
            foreach (var permission in Permissions.All)
                o.AddPolicy(AdminPolicies.For(permission), p => p
                    .RequireAuthenticatedUser()
                    .RequireClaim(AdminClaims.AuthMethod, AdminClaims.MfaMethod)
                    .RequireAssertion(ctx => Permissions.Has(ctx.User, permission)));
        });

        services.AddAntiforgery(o =>
        {
            o.HeaderName = AntiforgeryHeader;
            o.Cookie.Name = CookieName(env, "csrf");
            o.Cookie.HttpOnly = true;
            // Antiforgery refuses to issue a Secure cookie on a plain-http request. Only local
            // development (http://localhost:3000) is plain http; every other environment is
            // https end to end or behind a TLS proxy, and keeps Always.
            o.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.Path = "/";
        });

        var dp = services.AddDataProtection()
            .SetApplicationName("MopBoss")
            .PersistKeysToDbContext<MopBossDbContext>();
        if (!string.IsNullOrWhiteSpace(keys.CertificatePath))
            dp.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(keys.CertificatePath, keys.CertificatePassword));

        services.AddScoped<AdminSessions>();
        services.AddScoped<AuditLog>();
        services.AddScoped<AdminAccounts>();
        services.AddSingleton<AccountEmailQueue>();
        services.AddHostedService<AccountEmailWorker>();
        if (smtp.IsConfigured) services.AddScoped<IAccountEmailSender, SmtpAccountEmailSender>();
        else services.AddScoped<IAccountEmailSender, LoggingAccountEmailSender>();
    }

    /// <summary>Per-IP limit on sign-in, code, reset and setup endpoints (account lockout covers per-account guessing).</summary>
    public static void AddAuthRateLimit(RateLimiterOptions options) =>
        options.AddPolicy(AuthRateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = AuthPermitLimit, Window = AuthWindow, QueueLimit = 0 }));

    /// <summary>
    /// Admin API responses are private: never cached, never indexed. Every state-changing admin
    /// request must carry a valid antiforgery token (in addition to SameSite=Strict cookies).
    /// Runs after authentication, because tokens are bound to the signed-in user.
    /// </summary>
    public static void UseCommandCenterProtection(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api/admin"))
            {
                await next();
                return;
            }
            context.Response.Headers.CacheControl = "no-store, private";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";

            var method = context.Request.Method;
            if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method))
            {
                var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        title = "Your page needs refreshing",
                        detail = "For your security this request was blocked. Refresh the page and try again.",
                        status = 400,
                        code = "csrf",
                    });
                    return;
                }
            }
            await next();
        });
    }
}
