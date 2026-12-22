using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Features.Auth;
using Forge.Api.Features.Billing;
using Forge.Api.Features.Catalog;
using Forge.Api.Features.Classes;
using Forge.Api.Features.Dashboard;
using Forge.Api.Features.Settings;
using Forge.Api.Features.Students;
using Forge.Api.Features.Webhooks;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.Payments;
using Forge.Api.Integrations.WhatsApp;
using Forge.Api.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var isTesting = builder.Environment.IsEnvironment("Testing");

// ---------------------------------------------------------------------------
// Database
// ---------------------------------------------------------------------------
// Testing hosts use an isolated in-memory store unless a real PostgreSQL connection string is supplied
// (integration tests run against PostgreSQL to exercise migrations, JSONB and relational constraints).
// The configuration is read when the DbContext is resolved because test hosts apply their overrides
// while the host is being built (after this top-level code has already executed).
var inMemoryTestDatabaseName = $"forge-tests-{Guid.NewGuid():N}";
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    var environment = sp.GetRequiredService<IHostEnvironment>();
    var connectionString = c.GetConnectionString("Default") ?? c["CONNECTION_STRING"];
    if (environment.IsEnvironment("Testing") && string.IsNullOrWhiteSpace(connectionString))
    {
        options.UseInMemoryDatabase(inMemoryTestDatabaseName);
        return;
    }

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("ConnectionStrings__Default não configurada.");
    }

    options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(5), null));
});

// Forwarded headers are only trusted from explicitly configured proxies (TRUSTED_PROXIES, comma-separated IPs/CIDRs).
// The container stack sets it to the private Docker networks; outside of them, X-Forwarded-* is ignored.
builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IConfiguration>((options, c) =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var entry in (c["TRUSTED_PROXIES"] ?? string.Empty)
                     .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(entry, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else if (System.Net.IPNetwork.TryParse(entry, out var network))
            {
                options.KnownIPNetworks.Add(network);
            }
        }
    });

// ---------------------------------------------------------------------------
// Options (bound from environment variables / appsettings)
// ---------------------------------------------------------------------------
// Options are resolved from the final IConfiguration (including test-host overrides)
// rather than captured from builder.Configuration before the host is fully configured.
builder.Services.AddSingleton(sp =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    return new AppOptions
    {
        PublicAppUrl = (c["PUBLIC_APP_URL"] ?? "http://localhost:8080").TrimEnd('/'),
        TimeZone = c["APP_TIMEZONE"] ?? "America/Sao_Paulo",
        AdminEmail = c["ADMIN_EMAIL"] ?? "admin@forge.local",
        AdminInitialPassword = c["ADMIN_INITIAL_PASSWORD"] ?? string.Empty,
        AdminForcePasswordChange = GetBool(c, "ADMIN_FORCE_PASSWORD_CHANGE", true),
        SeedDemoData = GetBool(c, "SEED_DEMO_DATA", false),
        AutomationIntervalSeconds = GetInt(c, "AUTOMATION_INTERVAL_SECONDS", 60),
        PaymentReconcileMinutes = GetInt(c, "PAYMENT_RECONCILE_MINUTES", 5),
        CookieSecure = AppOptions.ParseCookieSecure(c["COOKIE_SECURE"]),
    };
});
builder.Services.AddSingleton(sp =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    return new PaymentOptions
    {
        Provider = c["PAYMENT_PROVIDER"] ?? "Asaas",
        AsaasApiKey = c["ASAAS_API_KEY"] ?? string.Empty,
        AsaasBaseUrl = c["ASAAS_BASE_URL"] ?? "https://api-sandbox.asaas.com/v3",
        AsaasWebhookToken = c["ASAAS_WEBHOOK_TOKEN"] ?? string.Empty,
        CheckoutExpiryMinutes = GetInt(c, "PAYMENT_CHECKOUT_EXPIRY_MINUTES", 1440),
    };
});
builder.Services.AddSingleton(sp =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    return new WhatsAppOptions
    {
        PhoneNumberId = c["WHATSAPP_PHONE_NUMBER_ID"] ?? string.Empty,
        AccessToken = c["WHATSAPP_ACCESS_TOKEN"] ?? string.Empty,
        AppSecret = c["WHATSAPP_APP_SECRET"] ?? string.Empty,
        WebhookVerifyToken = c["WHATSAPP_WEBHOOK_VERIFY_TOKEN"] ?? string.Empty,
        ApiVersion = c["WHATSAPP_API_VERSION"] ?? "v27.0",
        DefaultTemplateName = c["WHATSAPP_TEMPLATE_NAME"] ?? "mensalidade_vencida",
        DefaultTemplateLanguage = c["WHATSAPP_TEMPLATE_LANGUAGE"] ?? "pt_BR",
        SendDelayMs = GetInt(c, "WHATSAPP_SEND_DELAY_MS", 300),
    };
});
builder.Services.AddSingleton<IAppClock, AppClock>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<WhatsAppService>();
builder.Services.AddHttpClient("asaas", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient("whatsapp", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<IPaymentGateway, AsaasPaymentGateway>();
builder.Services.AddSingleton<IWhatsAppGateway, MetaWhatsAppGateway>();
if (!isTesting)
{
    builder.Services.AddHostedService<BillingAutomationWorker>();
    var keysPath = config["DATA_PROTECTION_KEYS_PATH"];
    if (!string.IsNullOrWhiteSpace(keysPath))
    {
        Directory.CreateDirectory(keysPath);
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
            .SetApplicationName("Forge");
    }
}

// ---------------------------------------------------------------------------
// Identity, cookies and authorization
// ---------------------------------------------------------------------------
builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
    {
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredUniqueChars = 5;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "forge_auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
    .Configure<IConfiguration>((options, c) =>
    {
        options.Cookie.SecurePolicy = AppOptions.ParseCookieSecure(c["COOKIE_SECURE"]) switch
        {
            CookieSecureMode.Always => CookieSecurePolicy.Always,
            CookieSecureMode.None => CookieSecurePolicy.None,
            _ => CookieSecurePolicy.SameAsRequest,
        };
    });
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromSeconds(30);
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(DbSeeder.AdminRole));
    options.AddPolicy("AdminOrReception", policy => policy.RequireRole(DbSeeder.AdminRole, DbSeeder.ReceptionRole));
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        var response = context.HttpContext.Response;
        var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 60;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        response.ContentType = "application/json; charset=utf-8";
        await response.WriteAsJsonAsync(
            new { code = "rate_limited", message = "Muitas requisições. Aguarde alguns instantes e tente novamente." },
            token);
    };

    static RateLimitPartition<string> FixedWindow(HttpContext context, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: RateLimitClientKey(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });

    options.AddPolicy("auth", context => FixedWindow(context, 20));
    options.AddPolicy("sensitive", context => FixedWindow(context, 20));
    options.AddPolicy("public", context => FixedWindow(context, 60));
    options.AddPolicy("webhooks", context => FixedWindow(context, 120));
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Surface malformed JSON, invalid enums and bad query/route values as BadHttpRequestException
// so the error middleware answers every invalid request with the same JSON envelope.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

var app = builder.Build();

// ---------------------------------------------------------------------------
// Database migration and seed
// ---------------------------------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.IsInMemory())
    {
        await db.Database.EnsureCreatedAsync();
    }
    else
    {
        await db.Database.MigrateAsync();
    }

    await DbSeeder.SeedAsync(scope.ServiceProvider, app.Configuration);
}

// ---------------------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------------------
app.UseForwardedHeaders();

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Client disconnected; nothing to write.
    }
    catch (BadHttpRequestException ex)
    {
        // Malformed JSON, invalid enum values and oversized bodies surface as 400/413 instead of 500.
        app.Logger.LogWarning(ex, "Requisição inválida em {Method} {Path}", context.Request.Method, context.Request.Path);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = ex.StatusCode;
            context.Response.ContentType = "application/json; charset=utf-8";
            var message = ex.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? "Requisição muito grande."
                : "Dados da requisição inválidos.";
            await context.Response.WriteAsJsonAsync(new { message });
        }
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Erro não tratado em {Method} {Path}", context.Request.Method, context.Request.Path);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new { message = "Erro interno do servidor. Tente novamente em instantes." });
        }
    }
});

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<RequestBodyLimitMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.UseAuthentication();
app.UseMiddleware<AccountStateMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health", async (AppDbContext db) =>
{
    try
    {
        await db.Database.CanConnectAsync();
        return Results.Ok(new { status = "ok", service = "forge-api", timestamp = DateTimeOffset.UtcNow });
    }
    catch
    {
        return Results.Json(new { status = "unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous().WithTags("Infraestrutura");

app.MapAuthEndpoints();
app.MapCatalogEndpoints();
app.MapStudentEndpoints();
app.MapClassEndpoints();
app.MapBillingEndpoints();
app.MapDashboardEndpoints();
app.MapSettingsEndpoints();
app.MapWebhookEndpoints();

app.Run();

static int GetInt(IConfiguration configuration, string key, int fallback) =>
    int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

static bool GetBool(IConfiguration configuration, string key, bool fallback) =>
    bool.TryParse(configuration[key], out var value) ? value : fallback;

// Rate limit partitions combine the authenticated user (when available) with the client IP.
static string RateLimitClientKey(HttpContext context)
{
    var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    var userId = context.User.GetUserId();
    return userId is null ? ip : $"{userId.Value:N}:{ip}";
}

public partial class Program;
