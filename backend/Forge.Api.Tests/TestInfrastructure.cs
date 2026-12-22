using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.Payments;
using Forge.Api.Integrations.WhatsApp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Forge.Api.Tests;

public static class TestJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

public sealed class TestClock : IAppClock
{
    private static readonly TimeSpan SaoPauloOffset = TimeSpan.FromHours(-3);

    public DateTimeOffset UtcNow { get; set; } = new(2026, 6, 10, 15, 0, 0, TimeSpan.Zero);

    public DateTimeOffset ToLocal(DateTimeOffset value) => value.ToOffset(SaoPauloOffset);

    public DateOnly Today => DateOnly.FromDateTime(ToLocal(UtcNow).DateTime);

    public TimeOnly TimeOfDay => TimeOnly.FromDateTime(ToLocal(UtcNow).DateTime);

    /// <summary>Sets the clock from a Sao Paulo local date and time.</summary>
    public void SetLocal(int year, int month, int day, int hour, int minute = 0) =>
        UtcNow = new DateTimeOffset(year, month, day, hour, minute, 0, SaoPauloOffset).ToUniversalTime();
}

public sealed class FakePaymentGateway : IPaymentGateway
{
    private int _checkoutCounter;

    public string Provider => "Asaas";
    public bool IsConfigured { get; set; } = true;
    public List<string> CancelledCheckouts { get; } = [];
    public List<string> RefundedPayments { get; } = [];
    public CheckoutStatusResult? StatusResult { get; set; }
    public Queue<CheckoutStatusResult> StatusQueue { get; } = new();

    public Task<CheckoutResult> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct)
    {
        var number = Interlocked.Increment(ref _checkoutCounter);
        var id = $"chk_test_{number:000}";
        return Task.FromResult(new CheckoutResult(
            Provider,
            id,
            $"https://sandbox.asaas.com/checkout/{id}",
            DateTimeOffset.UtcNow.AddHours(24),
            $"{{\"id\":\"{id}\",\"link\":\"https://sandbox.asaas.com/checkout/{id}\"}}"));
    }

    public Task<CheckoutStatusResult> GetCheckoutStatusAsync(string checkoutId, CancellationToken ct)
    {
        if (StatusQueue.Count > 0)
        {
            return Task.FromResult(StatusQueue.Dequeue());
        }

        return Task.FromResult(StatusResult ?? new CheckoutStatusResult(GatewayCheckoutStatus.Pending, null, null, null, "{}"));
    }

    public Task CancelCheckoutAsync(string checkoutId, CancellationToken ct)
    {
        CancelledCheckouts.Add(checkoutId);
        return Task.CompletedTask;
    }

    public Task RefundPaymentAsync(string paymentId, CancellationToken ct)
    {
        RefundedPayments.Add(paymentId);
        return Task.CompletedTask;
    }
}

public sealed class FakeWhatsAppGateway : IWhatsAppGateway
{
    private int _messageCounter;

    public bool IsConfigured { get; set; } = true;
    public List<WhatsAppTemplateMessage> Sent { get; } = [];
    public WhatsAppConnectionResult ConnectionResult { get; set; } = new(true, "5511999990000", "Forge Test", null);

    public Task<WhatsAppSendResult> SendTemplateAsync(WhatsAppTemplateMessage message, CancellationToken ct)
    {
        Sent.Add(message);
        var number = Interlocked.Increment(ref _messageCounter);
        return Task.FromResult(new WhatsAppSendResult($"wamid.test.{number}", "{\"messages\":[{\"id\":\"wamid.test\"}]}"));
    }

    public Task<WhatsAppConnectionResult> TestConnectionAsync(CancellationToken ct) => Task.FromResult(ConnectionResult);
}

public sealed class ForgeApiFactory : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@forge.test";
    public const string AdminPassword = "Forge@2026!TestAdmin";
    public const string AsaasWebhookToken = "test-asaas-webhook-token";
    public const string WhatsAppAppSecret = "test-whatsapp-app-secret";
    public const string WhatsAppVerifyToken = "test-whatsapp-verify-token";

    private readonly IReadOnlyDictionary<string, string?> _configOverrides;

    public ForgeApiFactory(IReadOnlyDictionary<string, string?>? configOverrides = null, bool forceAdminPasswordChange = false)
    {
        _configOverrides = configOverrides ?? new Dictionary<string, string?>();
        ForceAdminPasswordChange = forceAdminPasswordChange;
    }

    public bool ForceAdminPasswordChange { get; }
    public TestClock Clock { get; } = new();
    public FakePaymentGateway Payments { get; } = new();
    public FakeWhatsAppGateway WhatsApp { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ADMIN_EMAIL"] = AdminEmail,
                ["ADMIN_INITIAL_PASSWORD"] = AdminPassword,
                ["ADMIN_FORCE_PASSWORD_CHANGE"] = ForceAdminPasswordChange ? "true" : "false",
                ["SEED_DEMO_DATA"] = "false",
                ["PUBLIC_APP_URL"] = "http://localhost:8080",
                ["APP_TIMEZONE"] = "America/Sao_Paulo",
                ["ASAAS_API_KEY"] = "test-asaas-key",
                ["ASAAS_BASE_URL"] = "https://api-sandbox.asaas.com/v3",
                ["ASAAS_WEBHOOK_TOKEN"] = AsaasWebhookToken,
                ["WHATSAPP_PHONE_NUMBER_ID"] = "1234567890",
                ["WHATSAPP_ACCESS_TOKEN"] = "test-whatsapp-token",
                ["WHATSAPP_APP_SECRET"] = WhatsAppAppSecret,
                ["WHATSAPP_WEBHOOK_VERIFY_TOKEN"] = WhatsAppVerifyToken,
                ["WHATSAPP_SEND_DELAY_MS"] = "0",
            };
            foreach (var pair in _configOverrides)
            {
                settings[pair.Key] = pair.Value;
            }

            config.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAppClock>();
            services.AddSingleton<IAppClock>(Clock);
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(Payments);
            services.RemoveAll<IWhatsAppGateway>();
            services.AddSingleton<IWhatsAppGateway>(WhatsApp);
            // TestServer has no real socket, so a header lets tests simulate the proxy's remote IP
            // before ForwardedHeadersMiddleware runs (ignored when the header is absent).
            services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>();
        });
    }
}

public sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            var header = context.Request.Headers["X-Test-Remote-Ip"].ToString();
            if (IPAddress.TryParse(header, out var address))
            {
                context.Connection.RemoteIpAddress = address;
            }

            await nextMiddleware();
        });
        next(app);
    };
}

/// <summary>
/// Small cookie + CSRF aware HTTP helper mirroring the SPA's behavior.
/// </summary>
public sealed class ForgeClient
{
    private readonly HttpClient _http;
    private string? _csrfToken;

    public ForgeClient(ForgeApiFactory factory, bool includeCsrf = true)
    {
        _http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("http://localhost"),
        });
        IncludeCsrf = includeCsrf;
    }

    public bool IncludeCsrf { get; set; }

    public HttpClient Http => _http;

    public async Task<string> GetCsrfTokenAsync()
    {
        if (_csrfToken is not null)
        {
            return _csrfToken;
        }

        using var response = await _http.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies)
            {
                if (cookie.StartsWith("forge_csrf=", StringComparison.Ordinal))
                {
                    _csrfToken = cookie["forge_csrf=".Length..].Split(';')[0];
                    break;
                }
            }
        }

        if (_csrfToken is null)
        {
            throw new InvalidOperationException("CSRF cookie was not issued by /api/auth/csrf.");
        }

        return _csrfToken;
    }

    public Task<HttpResponseMessage> GetAsync(string path) => _http.GetAsync(path);

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        object? body = null,
        IDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, TestJson.Options), Encoding.UTF8, "application/json");
        }

        if (IncludeCsrf && method != HttpMethod.Get && method != HttpMethod.Head)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", await GetCsrfTokenAsync());
        }

        if (headers is not null)
        {
            foreach (var header in headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        return await _http.SendAsync(request);
    }

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null, IDictionary<string, string>? headers = null) =>
        SendAsync(HttpMethod.Post, path, body ?? new { }, headers);

    public async Task<HttpResponseMessage> PostRawAsync(
        string path, string rawJson, IDictionary<string, string>? headers = null, bool withCsrf = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json"),
        };
        if (withCsrf && IncludeCsrf)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", await GetCsrfTokenAsync());
        }

        if (headers is not null)
        {
            foreach (var header in headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        return await _http.SendAsync(request);
    }

    public Task<HttpResponseMessage> PutAsync(string path, object body) =>
        SendAsync(HttpMethod.Put, path, body);

    public Task<HttpResponseMessage> DeleteAsync(string path) =>
        SendAsync(HttpMethod.Delete, path);

    public async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        await PostAsync("/api/auth/login", new { email, password });

    public async Task<ForgeClient> LoginAdminAsync()
    {
        var response = await LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
        await AssertSuccessAsync(response, "admin login");
        return this;
    }

    public async Task<ForgeClient> LoginReceptionAsync(string email, string password)
    {
        var response = await LoginAsync(email, password);
        await AssertSuccessAsync(response, "reception login");
        return this;
    }

    public static string? HeaderValue(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
        {
            return string.Join(", ", values);
        }

        if (response.Content.Headers.TryGetValues(name, out var contentValues))
        {
            return string.Join(", ", contentValues);
        }

        return null;
    }

    public static IReadOnlyList<string> SetCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : [];

    public static async Task AssertSuccessAsync(HttpResponseMessage response, string context)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"{context} expected success but got {(int)response.StatusCode}: {body}");
        }
    }

    public static async Task AssertStatusAsync(HttpResponseMessage response, HttpStatusCode expected, string context)
    {
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"{context} expected {(int)expected} {expected} but got {(int)response.StatusCode}: {body}");
        }
    }
}
