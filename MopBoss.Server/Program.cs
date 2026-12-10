using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Admin;
using MopBoss.Server.Configuration;
using MopBoss.Server.Content;
using MopBoss.Server.Data;
using MopBoss.Server.Health;
using MopBoss.Server.Notifications;
using MopBoss.Server.Quotes;

namespace MopBoss.Server
{
    public class Program
    {
        public const string SiteCorsPolicy = "site";

        /// <summary>Largest request body the API accepts on any endpoint.</summary>
        public const long MaxRequestBodyBytes = 64 * 1024;

        public static async Task<int> Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            var env = builder.Environment.EnvironmentName;
            var config = builder.Configuration;
            SettingsFile.Add(config, config[SettingsFile.Variable]);
            var hosted = StartupValidation.IsHosted(env);

            // ---------- Configuration checks: refuse to start rather than misbehave ----------
            var smtp = config.GetSection(SmtpOptions.Section).Get<SmtpOptions>() ?? new SmtpOptions();
            var notifications = config.GetSection(NotificationOptions.Section).Get<NotificationOptions>() ?? new NotificationOptions();
            var proxy = config.GetSection(ReverseProxyOptions.Section).Get<ReverseProxyOptions>() ?? new ReverseProxyOptions();
            var origins = config.GetSection("Site:AllowedOrigins").Get<string[]>() ?? [];
            var connectionString = config.GetConnectionString(StartupValidation.ConnectionStringName);
            var adminOptions = config.GetSection(AdminOptions.Section).Get<AdminOptions>() ?? new AdminOptions();
            var keyProtection = config.GetSection(KeyProtectionOptions.Section).Get<KeyProtectionOptions>() ?? new KeyProtectionOptions();

            var otherConnectionNames = config.GetSection("ConnectionStrings").GetChildren().Select(c => c.Key);
            var (dbTarget, errors) = StartupValidation.ValidateDatabase(env, connectionString, otherConnectionNames);
            errors.AddRange(StartupValidation.ValidateSmtp(env, smtp));
            errors.AddRange(StartupValidation.ValidateNotifications(env, notifications, smtp));
            errors.AddRange(StartupValidation.ValidateReverseProxy(proxy));
            errors.AddRange(StartupValidation.ValidateSiteOrigins(env, origins));
            errors.AddRange(StartupValidation.ValidateAdmin(env, adminOptions, keyProtection));
            var siteOptions = config.GetSection(SiteOptions.Section).Get<SiteOptions>() ?? new SiteOptions();
            errors.AddRange(StartupValidation.ValidateSiteRefresh(env, siteOptions));
            errors.AddRange(StartupValidation.ValidateMedia(env,
                builder.Configuration.GetSection(MopBoss.Server.Media.MediaOptions.Section).Get<MopBoss.Server.Media.MediaOptions>() ?? new(),
                builder.Environment.ContentRootPath));
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "MopBoss.Server configuration is invalid:" + Environment.NewLine + " - " +
                    string.Join(Environment.NewLine + " - ", errors));

            // ---------- Services ----------
            builder.WebHost.ConfigureKestrel(k =>
            {
                k.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
                k.AddServerHeader = false;
            });

            // Uploads: authorization runs before any content-type check, so strangers always get 401.
            builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(o => o.SuppressConsumesConstraintForFormFileParameters = true);
            builder.Services.AddControllers().AddJsonOptions(o =>
                o.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            builder.Services.AddOpenApi();
            builder.Services.AddProblemDetails();
            // Kestrel reports client errors (e.g. a body over the size limit) as
            // BadHttpRequestException. Keep their status (413, 400...) instead of turning
            // them into 500s; everything else stays a 500 without details.
            builder.Services.Configure<ExceptionHandlerOptions>(o => o.StatusCodeSelector = ex =>
                ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError);
            builder.Services.AddSingleton(TimeProvider.System);

            // Quote requests live in SQL Server. Migrations are applied manually, never at startup.
            builder.Services.AddDbContext<MopBossDbContext>(options =>
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3)));
            builder.Services.AddScoped<QuoteSubmissionService>();
            builder.Services.AddScoped<ServiceCatalog>();
            builder.Services.AddSingleton<CommandCenterReadiness>();
            builder.Services.AddScoped<MopBoss.Server.Content.ContentReferences>();
            builder.Services.Configure<MopBoss.Server.Media.MediaOptions>(
                builder.Configuration.GetSection(MopBoss.Server.Media.MediaOptions.Section));
            builder.Services.AddSingleton<MopBoss.Server.Media.ImageProcessor>();
            builder.Services.AddSingleton<MopBoss.Server.Media.IMediaStorage, MopBoss.Server.Media.FileSystemMediaStorage>();
            builder.Services.AddScoped<MopBoss.Server.Content.ContentReferences>();
            builder.Services.Configure<MopBoss.Server.Media.MediaOptions>(builder.Configuration.GetSection(MopBoss.Server.Media.MediaOptions.Section));
            builder.Services.AddSingleton<MopBoss.Server.Media.ImageProcessor>();
            builder.Services.AddSingleton<MopBoss.Server.Media.IMediaStorage, MopBoss.Server.Media.FileSystemMediaStorage>();

            // Notifications: queued in the outbox with each request, delivered in the background.
            builder.Services.Configure<SmtpOptions>(config.GetSection(SmtpOptions.Section));
            builder.Services.Configure<NotificationOptions>(config.GetSection(NotificationOptions.Section));
            if (smtp.IsConfigured)
            {
                builder.Services.AddScoped<IQuoteNotifier, SmtpQuoteNotifier>();
                builder.Services.AddScoped<IApplicationNotifier, SmtpQuoteNotifier>();
            }
            else
            {
                builder.Services.AddScoped<IQuoteNotifier, LoggingQuoteNotifier>(); // never in Production (validated)
                builder.Services.AddScoped<IApplicationNotifier, LoggingQuoteNotifier>();
            }
            builder.Services.AddScoped<NotificationDispatcher>();
            builder.Services.AddScoped<ApplicationDispatcher>();
            if (notifications.WorkerEnabled)
                builder.Services.AddHostedService<NotificationWorker>();

            // Command Center: Identity, cookies, two-step sign-in, CSRF, sessions, audit, key storage.
            builder.AddCommandCenter(keyProtection, smtp);
            builder.Services.Configure<SiteOptions>(config.GetSection(SiteOptions.Section));
            builder.Services.AddHttpClient<ISiteRevalidator, SiteRevalidator>();

            builder.Services.AddHealthChecks()
                .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
                .AddCheck<SchemaHealthCheck>("schema", tags: ["ready"])
                .AddCheck<NotificationBacklogHealthCheck>("notifications", tags: ["ready"]);

            // Browsers may call the API only from the website. CORS is not access control:
            // anyone can still POST directly, which is what the rate limit and validation are for.
            builder.Services.AddCors(options => options.AddPolicy(SiteCorsPolicy, policy => policy
                .WithOrigins(origins)
                .WithMethods("POST")
                .WithHeaders("Content-Type", InquiriesController.IdempotencyHeader)));

            // Forwarded headers are honoured only from proxies listed in configuration, so a
            // visitor cannot fake their IP to dodge the rate limit.
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (var ip in proxy.KnownProxies) options.KnownProxies.Add(IPAddress.Parse(ip));
                foreach (var net in proxy.KnownNetworks) options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
            });

            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = (context, _) =>
                {
                    var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                        ? wait : RateLimits.InquiryWindow;
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                    return ValueTask.CompletedTask;
                };
                AdminSetup.AddAuthRateLimit(options);
                options.AddPolicy(RateLimits.InquiryPolicy, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = RateLimits.InquiryPermitLimit,
                            Window = RateLimits.InquiryWindow,
                            QueueLimit = 0,
                        }));
            });

            if (hosted)
                // No includeSubDomains for now: it would bind every subdomain of the site's domain to HTTPS.
                builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = false; });

            // ---------- Pipeline ----------
            var app = builder.Build();

            app.Logger.LogInformation(
                "Environment {Environment} uses database {Database}. Email: {Email}. Forwarded headers: {Proxy}.",
                dbTarget!.Environment, dbTarget.Database,
                smtp.IsConfigured ? "SMTP" : "not configured (logged only)",
                proxy.IsConfigured ? "trusted from configured proxies" : "ignored");
            if (hosted && !proxy.IsConfigured)
                app.Logger.LogWarning(
                    "No trusted reverse proxy is configured. If the API runs behind a proxy, every visitor " +
                    "shares one rate-limit bucket; set ReverseProxy:KnownProxies or KnownNetworks.");

            // IIS /api child application: routes keep their full /api/... paths (see IisChildApplication).
            app.Use((context, next) => { IisChildApplication.RestoreFullPath(context.Request); return next(); });
            // Explicit, so routes are matched after the path is restored (the implicit one runs first).
            app.UseRouting();

            if (proxy.IsConfigured) app.UseForwardedHeaders();

            app.UseExceptionHandler(); // ProblemDetails, no stack traces
            app.UseStatusCodePages();
            if (hosted) app.UseHsts();

            app.Use(async (context, next) =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers.XFrameOptions = "DENY";
                headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
                headers.CacheControl = "no-store";
                await next();
            });

            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
            }

            // Behind the site's /api forwarding in development the original request is plain
            // http://localhost; production always arrives as https (directly or via the proxy).
            // Server-to-server calls over loopback http (website -> content API) are not redirected.
            if (!app.Environment.IsDevelopment())
                app.UseWhen(c => !IisChildApplication.IsLocalPlainHttp(c), b => b.UseHttpsRedirection());

            app.UseCors(SiteCorsPolicy);
            app.UseRateLimiter();

            app.UseCommandCenterReadiness(); // before authentication: never touch a missing key ring
            app.UseAuthentication();
            app.UseCommandCenterProtection(); // no-store, noindex, antiforgery on /api/admin
            app.UseAuthorization();

            app.MapControllers();

            // Liveness: the process answers. Readiness: database reachable and email not stuck.
            // Both return only Healthy / Degraded / Unhealthy, never details.
            app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
            app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });

            if (args.Length > 0 && AdminProvisioning.Commands.Contains(args[0]))
                return await AdminProvisioning.RunAsync(app.Services, args[0], args[1..], Console.Out);
            if (args.Length > 0 && args[0] == SchemaCommand.Name)
                return await SchemaCommand.RunAsync(app.Services, Console.Out);

            await app.RunAsync();
            return 0;
        }
    }
}
