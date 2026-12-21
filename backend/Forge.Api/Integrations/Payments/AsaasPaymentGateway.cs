using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forge.Api.Infrastructure;

namespace Forge.Api.Integrations.Payments;

/// <summary>
/// Asaas Checkout integration (hosted payment page with Pix and credit card).
/// Card data never touches this application.
/// </summary>
public sealed class AsaasPaymentGateway(
    IHttpClientFactory httpClientFactory,
    PaymentOptions options,
    AppOptions appOptions) : IPaymentGateway
{
    public string Provider => "Asaas";

    public bool IsConfigured =>
        string.Equals(options.Provider, "Asaas", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(options.AsaasApiKey) &&
        !string.IsNullOrWhiteSpace(options.AsaasBaseUrl);

    public async Task<CheckoutResult> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct)
    {
        EnsureConfigured();
        var client = CreateClient();
        var baseUrl = options.AsaasBaseUrl.TrimEnd('/');
        var appUrl = appOptions.PublicAppUrl.TrimEnd('/');
        var minutes = Math.Clamp(options.CheckoutExpiryMinutes, 10, 1440);

        var payload = new
        {
            billingTypes = new[] { "PIX", "CREDIT_CARD" },
            chargeTypes = new[] { "DETACHED" },
            minutesToExpire = minutes,
            externalReference = request.InvoiceId.ToString(),
            callback = new
            {
                successUrl = $"{appUrl}/mensalidades?pagamento=sucesso",
                cancelUrl = $"{appUrl}/mensalidades?pagamento=cancelado",
                expiredUrl = $"{appUrl}/mensalidades?pagamento=expirado",
            },
            items = new[]
            {
                new
                {
                    name = request.Description,
                    description = $"Mensalidade {request.ReferenceMonth} - vencimento {request.DueDate:dd/MM/yyyy}",
                    quantity = 1,
                    value = request.Amount,
                },
            },
        };

        using var response = await client.PostAsJsonAsync($"{baseUrl}/checkouts", payload, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new PaymentGatewayException(ExtractError(body, "Não foi possível criar o checkout no Asaas."));
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var id = GetString(root, "id");
        var link = GetString(root, "link");
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(link))
        {
            throw new PaymentGatewayException("O Asaas não retornou o link do checkout.");
        }

        return new CheckoutResult(
            Provider,
            id,
            link,
            DateTimeOffset.UtcNow.AddMinutes(minutes),
            Truncate(body, 20000));
    }

    public async Task<CheckoutStatusResult> GetCheckoutStatusAsync(string checkoutId, CancellationToken ct)
    {
        EnsureConfigured();
        var client = CreateClient();
        var baseUrl = options.AsaasBaseUrl.TrimEnd('/');
        using var response = await client.GetAsync($"{baseUrl}/checkouts/{Uri.EscapeDataString(checkoutId)}", ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new PaymentGatewayException(ExtractError(body, "Não foi possível consultar o checkout no Asaas."));
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var rawStatus = (GetString(root, "status") ?? string.Empty).ToUpperInvariant();
        var status = rawStatus switch
        {
            "PAID" => GatewayCheckoutStatus.Paid,
            "CANCELED" or "CANCELLED" => GatewayCheckoutStatus.Cancelled,
            "EXPIRED" => GatewayCheckoutStatus.Expired,
            "ACTIVE" or "PENDING" => GatewayCheckoutStatus.Pending,
            _ => GatewayCheckoutStatus.Unknown,
        };

        string? paymentId = null;
        decimal? paidAmount = null;
        DateTimeOffset? paidAt = null;

        if (root.TryGetProperty("payment", out var payment))
        {
            if (payment.ValueKind == JsonValueKind.String)
            {
                paymentId = payment.GetString();
            }
            else if (payment.ValueKind == JsonValueKind.Object)
            {
                paymentId = GetString(payment, "id");
                paidAmount = GetDecimal(payment, "value") ?? GetDecimal(payment, "netValue");
                paidAt = ParseDate(GetString(payment, "paymentDate") ?? GetString(payment, "confirmedDate") ?? GetString(payment, "clientPaymentDate"));
            }
        }

        return new CheckoutStatusResult(status, paymentId, paidAmount, paidAt, Truncate(body, 20000));
    }

    public async Task CancelCheckoutAsync(string checkoutId, CancellationToken ct)
    {
        EnsureConfigured();
        var client = CreateClient();
        var baseUrl = options.AsaasBaseUrl.TrimEnd('/');
        using var response = await client.PostAsync($"{baseUrl}/checkouts/{Uri.EscapeDataString(checkoutId)}/cancel", content: null, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new PaymentGatewayException(ExtractError(body, "Não foi possível cancelar o checkout no Asaas."));
        }
    }

    public async Task RefundPaymentAsync(string paymentId, CancellationToken ct)
    {
        EnsureConfigured();
        if (string.IsNullOrWhiteSpace(paymentId))
        {
            throw new PaymentGatewayException(
                "O identificador do pagamento no Asaas não está disponível. Faça o estorno pelo painel do provedor e registre o estorno no Forge.");
        }

        var client = CreateClient();
        var baseUrl = options.AsaasBaseUrl.TrimEnd('/');
        using var response = await client.PostAsync($"{baseUrl}/payments/{Uri.EscapeDataString(paymentId)}/refund", content: null, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new PaymentGatewayException(ExtractError(body, "Não foi possível estornar o pagamento no Asaas."));
        }
    }

    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient("asaas");
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("access_token", options.AsaasApiKey);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Forge/1.0");
        return client;
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
        {
            throw new PaymentGatewayException(
                "A integração de pagamentos ainda não está configurada. Preencha ASAAS_API_KEY e ASAAS_BASE_URL no ambiente.");
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static decimal? GetDecimal(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.Number when property.TryGetDecimal(out var value) => value,
            JsonValueKind.String when decimal.TryParse(property.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
    }

    private static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) ? parsed : null;

    private static string ExtractError(string body, string fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var errors = root.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(e => GetString(e, "description")).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
                : null;
            return errors ?? GetString(root, "message") ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
