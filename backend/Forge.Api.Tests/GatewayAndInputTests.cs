using System.Net;
using System.Text;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.Payments;
using Forge.Api.Integrations.WhatsApp;

namespace Forge.Api.Tests;

public sealed class GatewayAndInputTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, string? Body, HttpRequestMessage Request)> Requests { get; } = [];
        public Func<HttpRequestMessage, string?, HttpResponseMessage> Responder { get; set; } =
            (_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        public Exception? Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!, body, request));
            if (Throw is not null)
            {
                throw Throw;
            }

            return Responder(request, body);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (AsaasPaymentGateway Gateway, StubHandler Handler) CreateAsaasGateway(string? apiKey = "asaas_key_123")
    {
        var handler = new StubHandler();
        var options = new PaymentOptions
        {
            Provider = "Asaas",
            AsaasApiKey = apiKey ?? string.Empty,
            AsaasBaseUrl = "https://api-sandbox.asaas.com/v3",
            AsaasWebhookToken = "webhook-token",
            CheckoutExpiryMinutes = 60,
        };
        var gateway = new AsaasPaymentGateway(
            new StubHttpClientFactory(handler),
            options,
            new AppOptions { PublicAppUrl = "http://localhost:8080/" });
        return (gateway, handler);
    }

    [Fact]
    public async Task Asaas_gateway_creates_checkout_with_expected_payload_and_auth_header()
    {
        var (gateway, handler) = CreateAsaasGateway();
        Assert.True(gateway.IsConfigured);
        Assert.Equal("Asaas", gateway.Provider);

        handler.Responder = (_, _) => Json("""{"id":"chk_123","link":"https://sandbox.asaas.com/checkout/abc","status":"ACTIVE"}""");
        var before = DateTimeOffset.UtcNow;
        var invoiceId = Guid.NewGuid();
        var result = await gateway.CreateCheckoutAsync(
            new CheckoutRequest(invoiceId, 179.90m, new DateOnly(2026, 6, 10), "Mensalidade Artes Marciais Mensal", "Ana Clara Souza", "ana@forge.test", "+5511987650101", "06/2026"),
            CancellationToken.None);

        Assert.Equal("Asaas", result.Provider);
        Assert.Equal("chk_123", result.CheckoutId);
        Assert.Equal("https://sandbox.asaas.com/checkout/abc", result.CheckoutUrl);
        Assert.InRange(result.ExpiresAt, before.AddMinutes(59), DateTimeOffset.UtcNow.AddMinutes(61));
        Assert.Contains("chk_123", result.RawJson);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api-sandbox.asaas.com/v3/checkouts", request.Uri.ToString());
        Assert.Equal("asaas_key_123", request.Request.Headers.GetValues("access_token").Single());
        var body = request.Body!;
        Assert.Contains("\"billingTypes\":[\"PIX\",\"CREDIT_CARD\"]", body);
        Assert.Contains("\"chargeTypes\":[\"DETACHED\"]", body);
        Assert.Contains("\"minutesToExpire\":60", body);
        Assert.Contains($"\"externalReference\":\"{invoiceId}\"", body);
        Assert.Contains("http://localhost:8080/mensalidades?pagamento=sucesso", body);
        Assert.Contains("http://localhost:8080/mensalidades?pagamento=cancelado", body);
        Assert.Contains("http://localhost:8080/mensalidades?pagamento=expirado", body);
        Assert.Contains("\"name\":\"Mensalidade Artes Marciais Mensal\"", body);
        Assert.Contains("\"value\":179.90", body);
    }

    [Fact]
    public async Task Asaas_gateway_maps_checkout_statuses_and_errors()
    {
        var (gateway, handler) = CreateAsaasGateway();

        handler.Responder = (_, _) => Json("""{"id":"chk_123","status":"PAID","payment":{"id":"pay_1","value":179.90,"paymentDate":"2026-06-10"}}""");
        var paid = await gateway.GetCheckoutStatusAsync("chk_123", CancellationToken.None);
        Assert.Equal(GatewayCheckoutStatus.Paid, paid.Status);
        Assert.Equal("pay_1", paid.PaymentId);
        Assert.Equal(179.90m, paid.PaidAmount);
        Assert.NotNull(paid.PaidAt);
        Assert.Equal("https://api-sandbox.asaas.com/v3/checkouts/chk_123", handler.Requests[^1].Uri.ToString());

        foreach (var (raw, expected) in new[]
                 {
                     ("{\"status\":\"CANCELED\"}", GatewayCheckoutStatus.Cancelled),
                     ("{\"status\":\"EXPIRED\"}", GatewayCheckoutStatus.Expired),
                     ("{\"status\":\"ACTIVE\"}", GatewayCheckoutStatus.Pending),
                     ("{\"status\":\"SOMETHING_NEW\"}", GatewayCheckoutStatus.Unknown),
                 })
        {
            handler.Responder = (_, _) => Json(raw);
            Assert.Equal(expected, (await gateway.GetCheckoutStatusAsync("chk_123", CancellationToken.None)).Status);
        }

        handler.Responder = (_, _) => Json("""{"errors":[{"code":"invalid_api_key","description":"Chave de API inválida."}]}""", HttpStatusCode.Unauthorized);
        var createError = await Assert.ThrowsAsync<PaymentGatewayException>(() =>
            gateway.CreateCheckoutAsync(new CheckoutRequest(Guid.NewGuid(), 10m, new DateOnly(2026, 6, 10), "Teste", null, null, null, null), CancellationToken.None));
        Assert.Equal("Chave de API inválida.", createError.Message);

        handler.Responder = (_, _) => Json("""{"message":"Limite de requisições excedido."}""", HttpStatusCode.TooManyRequests);
        var statusError = await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.GetCheckoutStatusAsync("chk_123", CancellationToken.None));
        Assert.Equal("Limite de requisições excedido.", statusError.Message);

        handler.Responder = (_, _) => Json("""{"id":"chk_123"}""");
        var missingLink = await Assert.ThrowsAsync<PaymentGatewayException>(() =>
            gateway.CreateCheckoutAsync(new CheckoutRequest(Guid.NewGuid(), 10m, new DateOnly(2026, 6, 10), "Teste", null, null, null, null), CancellationToken.None));
        Assert.Contains("link", missingLink.Message);

        handler.Responder = (_, _) => new HttpResponseMessage(HttpStatusCode.OK);
        await gateway.CancelCheckoutAsync("chk_123", CancellationToken.None);
        Assert.Equal(HttpMethod.Post, handler.Requests[^1].Method);
        Assert.Equal("https://api-sandbox.asaas.com/v3/checkouts/chk_123/cancel", handler.Requests[^1].Uri.ToString());

        handler.Responder = (_, _) => Json("""{"errors":[{"description":"Cobrança não encontrada."}]}""", HttpStatusCode.NotFound);
        var cancelError = await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.CancelCheckoutAsync("chk_404", CancellationToken.None));
        Assert.Equal("Cobrança não encontrada.", cancelError.Message);

        handler.Responder = (_, _) => new HttpResponseMessage(HttpStatusCode.OK);
        await gateway.RefundPaymentAsync("pay_1", CancellationToken.None);
        Assert.Equal(HttpMethod.Post, handler.Requests[^1].Method);
        Assert.Equal("https://api-sandbox.asaas.com/v3/payments/pay_1/refund", handler.Requests[^1].Uri.ToString());

        var noPaymentId = await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.RefundPaymentAsync(string.Empty, CancellationToken.None));
        Assert.Contains("identificador", noPaymentId.Message);
    }

    [Fact]
    public async Task Asaas_gateway_reports_missing_configuration()
    {
        var (gateway, _) = CreateAsaasGateway(apiKey: null);
        Assert.False(gateway.IsConfigured);
        var error = await Assert.ThrowsAsync<PaymentGatewayException>(() =>
            gateway.CreateCheckoutAsync(new CheckoutRequest(Guid.NewGuid(), 10m, new DateOnly(2026, 6, 10), "Teste", null, null, null, null), CancellationToken.None));
        Assert.Contains("não está configurada", error.Message);
        await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.GetCheckoutStatusAsync("chk", CancellationToken.None));
        await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.CancelCheckoutAsync("chk", CancellationToken.None));
        await Assert.ThrowsAsync<PaymentGatewayException>(() => gateway.RefundPaymentAsync("pay", CancellationToken.None));
    }

    private static (MetaWhatsAppGateway Gateway, StubHandler Handler) CreateMetaGateway()
    {
        var handler = new StubHandler();
        var options = new WhatsAppOptions
        {
            PhoneNumberId = "1234567890",
            AccessToken = "wa_access_token",
            AppSecret = "app_secret",
            WebhookVerifyToken = "verify_token",
            ApiVersion = "v27.0",
        };
        return (new MetaWhatsAppGateway(new StubHttpClientFactory(handler), options), handler);
    }

    [Fact]
    public async Task Meta_whatsapp_gateway_sends_template_with_body_and_url_button_parameters()
    {
        var (gateway, handler) = CreateMetaGateway();
        Assert.True(gateway.IsConfigured);

        handler.Responder = (_, _) => Json("""{"messaging_product":"whatsapp","contacts":[{"wa_id":"5511987650101"}],"messages":[{"id":"wamid.HBgM"}]}""");
        var result = await gateway.SendTemplateAsync(
            new WhatsAppTemplateMessage("+5511987650101", "mensalidade_vencida", "pt_BR", ["Ana", "06/2026", "05/06/2026"], "tok_public_123"),
            CancellationToken.None);

        Assert.Equal("wamid.HBgM", result.ProviderMessageId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://graph.facebook.com/v27.0/1234567890/messages", request.Uri.ToString());
        Assert.Equal("Bearer", request.Request.Headers.Authorization?.Scheme);
        Assert.Equal("wa_access_token", request.Request.Headers.Authorization?.Parameter);
        var body = request.Body!;
        Assert.Contains("\"messaging_product\":\"whatsapp\"", body);
        Assert.Contains("\"to\":\"5511987650101\"", body);
        Assert.Contains("\"type\":\"template\"", body);
        Assert.Contains("\"name\":\"mensalidade_vencida\"", body);
        Assert.Contains("\"code\":\"pt_BR\"", body);
        Assert.Contains("\"type\":\"body\"", body);
        Assert.Contains("\"text\":\"Ana\"", body);
        Assert.Contains("\"text\":\"06/2026\"", body);
        Assert.Contains("\"text\":\"05/06/2026\"", body);
        Assert.Contains("\"type\":\"button\"", body);
        Assert.Contains("\"sub_type\":\"url\"", body);
        Assert.Contains("\"index\":\"0\"", body);
        Assert.Contains("\"text\":\"tok_public_123\"", body);

        // Without a button parameter only the body component is sent
        handler.Responder = (_, _) => Json("""{"messages":[{"id":"wamid.2"}]}""");
        await gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "aviso", "pt_BR", ["Ana"], null), CancellationToken.None);
        Assert.DoesNotContain("\"sub_type\":\"url\"", handler.Requests[^1].Body!);
        Assert.Contains("\"type\":\"body\"", handler.Requests[^1].Body!);

        // Provider error message is surfaced
        handler.Responder = (_, _) => Json("""{"error":{"message":"(#132000) Number of parameters does not match","type":"OAuthException","code":132000}}""", HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "mensalidade_vencida", "pt_BR", ["Ana"], null), CancellationToken.None));
        Assert.Contains("Number of parameters does not match", error.Message);

        // Missing message id is treated as a failure
        handler.Responder = (_, _) => Json("""{"messages":[]}""");
        var noId = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "mensalidade_vencida", "pt_BR", ["Ana"], null), CancellationToken.None));
        Assert.Contains("identificador", noId.Message);
    }

    [Fact]
    public async Task Meta_whatsapp_gateway_tests_connection_and_handles_failures()
    {
        var (gateway, handler) = CreateMetaGateway();

        handler.Responder = (_, _) => Json("""{"display_phone_number":"55 11 99999-0000","verified_name":"Forge Academia"}""");
        var ok = await gateway.TestConnectionAsync(CancellationToken.None);
        Assert.True(ok.Connected);
        Assert.Equal("55 11 99999-0000", ok.DisplayPhoneNumber);
        Assert.Equal("Forge Academia", ok.VerifiedName);
        Assert.Null(ok.Error);
        Assert.Equal("https://graph.facebook.com/v27.0/1234567890?fields=display_phone_number,verified_name", handler.Requests[^1].Uri.ToString());

        handler.Responder = (_, _) => Json("""{"error":{"message":"Invalid OAuth access token."}}""", HttpStatusCode.Unauthorized);
        var rejected = await gateway.TestConnectionAsync(CancellationToken.None);
        Assert.False(rejected.Connected);
        Assert.Equal("Invalid OAuth access token.", rejected.Error);

        handler.Throw = new HttpRequestException("network down");
        var network = await gateway.TestConnectionAsync(CancellationToken.None);
        Assert.False(network.Connected);
        Assert.Contains("Não foi possível conectar", network.Error);

        handler.Throw = null;
        handler.Responder = (_, _) => Json("""{"error":{"message":"Token expirado."}}""", HttpStatusCode.Unauthorized);
        var sendError = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "t", "pt_BR", ["A"], null), CancellationToken.None));
        Assert.Equal("Token expirado.", sendError.Message);

        var unconfigured = new MetaWhatsAppGateway(
            new StubHttpClientFactory(handler),
            new WhatsAppOptions { PhoneNumberId = "1", AccessToken = "", AppSecret = "s", WebhookVerifyToken = "v" });
        Assert.False(unconfigured.IsConfigured);
        await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            unconfigured.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "t", "pt_BR", ["A"], null), CancellationToken.None));
        var testResult = await unconfigured.TestConnectionAsync(CancellationToken.None);
        Assert.False(testResult.Connected);
        Assert.Contains("não configuradas", testResult.Error);
    }

    [Fact]
    public void Input_helpers_normalize_phone_dates_and_reminder_days()
    {
        Assert.Equal("+5511987654321", Input.NormalizePhone("(11) 98765-4321"));
        Assert.Equal("+5511987654321", Input.NormalizePhone("11987654321"));
        Assert.Equal("+5511987654321", Input.NormalizePhone("+55 11 98765-4321"));
        Assert.Equal("+551132224444", Input.NormalizePhone("(11) 3222-4444"));
        Assert.Null(Input.NormalizePhone("123"));
        Assert.Null(Input.NormalizePhone("(01) 98765-4321"));
        Assert.Null(Input.NormalizePhone(null));

        Assert.Equal(new DateOnly(2026, 2, 28), Input.DueDateFor("2026-02", 31));
        Assert.Equal(new DateOnly(2024, 2, 29), Input.DueDateFor("2024-02", 31));
        Assert.Equal(new DateOnly(2026, 6, 10), Input.DueDateFor("2026-06", 10));
        Assert.Equal(new DateOnly(2026, 6, 1), Input.DueDateFor("2026-06", 0));

        Assert.True(Input.IsValidReferenceMonth("2026-06"));
        Assert.False(Input.IsValidReferenceMonth("2026-13"));
        Assert.False(Input.IsValidReferenceMonth("2026-6"));
        Assert.Equal("06/2026", Input.FormatReferenceMonth("2026-06"));

        Assert.Equal(new[] { 1, 5, 10 }, Input.ParseReminderDays("10, 5, 1, x, 0, 400, 5").ToArray());
        Assert.Empty(Input.ParseReminderDays(null));

        Assert.Equal("Ana", Input.FirstName("  Ana Clara Souza "));
        Assert.Equal("Ana", Input.FirstName("Ana"));
        Assert.True(Input.IsValidEmail("ana@forge.test"));
        Assert.False(Input.IsValidEmail("ana@"));
        Assert.Null(Input.Clean("   "));
        Assert.Equal("ok", Input.Clean(" ok "));
        Assert.Equal("5511987654321", Input.Digits("+55 (11) 98765-4321"));
    }
}
