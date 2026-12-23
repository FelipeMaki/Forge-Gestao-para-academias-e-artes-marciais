using System.Net;
using System.Text;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.WhatsApp;
using Forge.Api.Services;

namespace Forge.Api.Tests;

public sealed class GatewayAndInputTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, string? Body, string? ContentType, HttpRequestMessage Request)> Requests { get; } = [];
        public Func<HttpRequestMessage, string?, HttpResponseMessage> Responder { get; set; } =
            (_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        public Exception? Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!, body, request.Content?.Headers.ContentType?.ToString(), request));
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

    private static ushort ReferenceCrc16(string value)
    {
        ushort crc = 0xFFFF;
        foreach (var character in value)
        {
            crc ^= (ushort)(character << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }

        return crc;
    }

    [Fact]
    public void Pix_service_builds_valid_br_code_payload_and_qr_png()
    {
        var gym = new GymSettings
        {
            PixKeyType = "cnpj",
            PixKey = "12.345.678/0001-90",
            PixHolderName = "João da Silva Academia",
            PixCity = "São Paulo",
        };
        Assert.True(PixService.IsConfigured(gym));

        var service = new PixService();
        var payload = service.BuildPayload(gym, 129.90m, "FORGE1234567890ABCDEF1234");

        Assert.StartsWith("000201", payload);
        Assert.Contains("br.gov.bcb.pix", payload);
        Assert.Contains("12345678000190", payload);
        Assert.Contains("5303986", payload);
        Assert.Contains("5406129.90", payload);
        Assert.Contains("5802BR", payload);
        Assert.Contains("5922JOAO DA SILVA ACADEMIA", payload);
        Assert.Contains("6009SAO PAULO", payload);
        Assert.Contains("62290525FORGE1234567890ABCDEF1234", payload);
        Assert.EndsWith("6304", payload[..^4]);
        Assert.Matches("^[0-9A-F]{4}$", payload[^4..]);
        Assert.Equal(payload[^4..], ReferenceCrc16(payload[..^4]).ToString("X4"));

        // Without an amount the optional field 54 is omitted.
        var noAmount = service.BuildPayload(gym, null, null);
        Assert.DoesNotContain("5406", noAmount);
        Assert.Contains("62070503***", noAmount);
        Assert.Equal(noAmount[^4..], ReferenceCrc16(noAmount[..^4]).ToString("X4"));

        // Key normalization covers every supported key type.
        Assert.Equal("12345678909", PixService.NormalizeKey("cpf", "123.456.789-09"));
        Assert.Equal("12345678000190", PixService.NormalizeKey("cnpj", "12.345.678/0001-90"));
        Assert.Equal("ana@forge.test", PixService.NormalizeKey("email", "  ANA@FORGE.TEST "));
        Assert.Equal("+5511987654321", PixService.NormalizeKey("phone", "(11) 98765-4321"));
        Assert.Equal("123e4567-e12b-12d1-a456-426655440000", PixService.NormalizeKey("random", "123E4567-E12B-12D1-A456-426655440000"));
        Assert.Null(PixService.NormalizeKey("cpf", "123"));
        Assert.Null(PixService.NormalizeKey("cnpj", "123"));
        Assert.Null(PixService.NormalizeKey("email", "invalido"));
        Assert.Null(PixService.NormalizeKey("phone", "123"));
        Assert.Null(PixService.NormalizeKey("random", "curto"));
        Assert.Null(PixService.NormalizeKey("unknown", "valor"));
        Assert.Null(PixService.NormalizeKey("cpf", ""));
        Assert.True(PixService.IsValidKeyType("email"));
        Assert.False(PixService.IsValidKeyType("iban"));

        var invoiceId = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        Assert.Equal("FORGE12345678123412341234", PixService.TxIdForInvoice(invoiceId));

        var png = service.GenerateQrPng(payload);
        Assert.True(png.Length > 100);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        var dataUrl = service.ToDataUrl(payload);
        Assert.StartsWith("data:image/png;base64,", dataUrl);
        Assert.Equal(png, Convert.FromBase64String(dataUrl["data:image/png;base64,".Length..]));

        var unconfigured = new GymSettings { PixKeyType = "cpf", PixKey = "123" };
        Assert.False(PixService.IsConfigured(unconfigured));
        Assert.Throws<InvalidOperationException>(() => service.BuildPayload(unconfigured, 10m, null));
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

    private static HttpResponseMessage MetaMessagingResponder(HttpRequestMessage request, string? _) =>
        request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
            ? Json("""{"id":"media_123"}""")
            : Json("""{"messaging_product":"whatsapp","contacts":[{"wa_id":"5511987650101"}],"messages":[{"id":"wamid.HBgM"}]}""");

    [Fact]
    public async Task Meta_whatsapp_gateway_uploads_pix_qr_and_sends_template_with_image_header()
    {
        var (gateway, handler) = CreateMetaGateway();
        Assert.True(gateway.IsConfigured);
        handler.Responder = MetaMessagingResponder;

        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03 };
        var result = await gateway.SendTemplateAsync(
            new WhatsAppTemplateMessage(
                "+5511987650101",
                "mensalidade_vencida",
                "pt_BR",
                ["Ana", "06/2026", "05/06/2026", "R$ 129,90"],
                png),
            CancellationToken.None);

        Assert.Equal("wamid.HBgM", result.ProviderMessageId);
        Assert.Equal(2, handler.Requests.Count);

        var upload = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.Equal("https://graph.facebook.com/v27.0/1234567890/media", upload.Uri.ToString());
        Assert.Equal("Bearer", upload.Request.Headers.Authorization?.Scheme);
        Assert.Equal("wa_access_token", upload.Request.Headers.Authorization?.Parameter);
        Assert.StartsWith("multipart/form-data", upload.ContentType ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name=messaging_product", upload.Body!);
        Assert.Contains("whatsapp", upload.Body!);
        Assert.Contains("name=file", upload.Body!);
        Assert.Matches("filename=\"?pix-[0-9a-f]{32}\\.png\"?", upload.Body!);
        Assert.Contains("image/png", upload.Body!);

        var message = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, message.Method);
        Assert.Equal("https://graph.facebook.com/v27.0/1234567890/messages", message.Uri.ToString());
        var body = message.Body!;
        Assert.Contains("\"messaging_product\":\"whatsapp\"", body);
        Assert.Contains("\"to\":\"5511987650101\"", body);
        Assert.Contains("\"type\":\"template\"", body);
        Assert.Contains("\"name\":\"mensalidade_vencida\"", body);
        Assert.Contains("\"code\":\"pt_BR\"", body);
        Assert.Contains("\"type\":\"header\"", body);
        Assert.Contains("\"type\":\"image\"", body);
        Assert.Contains("\"id\":\"media_123\"", body);
        Assert.Contains("\"type\":\"body\"", body);
        Assert.Contains("\"text\":\"Ana\"", body);
        Assert.Contains("\"text\":\"06/2026\"", body);
        Assert.Contains("\"text\":\"05/06/2026\"", body);
        Assert.Contains("\"text\":\"R$ 129,90\"", body);
        Assert.DoesNotContain("\"type\":\"button\"", body);
        Assert.DoesNotContain("sub_type", body);
        Assert.True(body.IndexOf("\"type\":\"header\"", StringComparison.Ordinal) < body.IndexOf("\"type\":\"body\"", StringComparison.Ordinal));

        // Without a header image only the body component is sent and no media upload happens.
        handler.Requests.Clear();
        handler.Responder = (_, _) => Json("""{"messages":[{"id":"wamid.2"}]}""");
        await gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "aviso", "pt_BR", ["Ana"], null), CancellationToken.None);
        var plain = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.facebook.com/v27.0/1234567890/messages", plain.Uri.ToString());
        Assert.DoesNotContain("\"type\":\"header\"", plain.Body!);
        Assert.Contains("\"type\":\"body\"", plain.Body!);
    }

    [Fact]
    public async Task Meta_whatsapp_gateway_surfaces_media_and_template_errors()
    {
        var (gateway, handler) = CreateMetaGateway();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };

        handler.Responder = (_, _) => Json("""{"error":{"message":"Media upload failed"}}""", HttpStatusCode.BadRequest);
        var uploadError = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "t", "pt_BR", ["Ana"], png), CancellationToken.None));
        Assert.Contains("Media upload failed", uploadError.Message);
        Assert.Single(handler.Requests);

        handler.Requests.Clear();
        handler.Responder = (_, _) => Json("""{}""");
        var missingMedia = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "t", "pt_BR", ["Ana"], png), CancellationToken.None));
        Assert.Contains("mídia", missingMedia.Message);

        handler.Responder = (request, _) => request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
            ? Json("""{"id":"media_123"}""")
            : Json("""{"error":{"message":"(#132000) Number of parameters does not match","type":"OAuthException","code":132000}}""", HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "mensalidade_vencida", "pt_BR", ["Ana"], png), CancellationToken.None));
        Assert.Contains("Number of parameters does not match", error.Message);

        handler.Responder = (request, _) => request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
            ? Json("""{"id":"media_123"}""")
            : Json("""{"messages":[]}""");
        var noId = await Assert.ThrowsAsync<WhatsAppGatewayException>(() =>
            gateway.SendTemplateAsync(new WhatsAppTemplateMessage("+5511987650101", "mensalidade_vencida", "pt_BR", ["Ana"], png), CancellationToken.None));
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
