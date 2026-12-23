using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Forge.Api.Tests;

public static class TestData
{
    public const string DefaultReferenceMonth = "2026-06";

    public static async Task<Guid> PlanIdAsync(ForgeClient client, string name = "Musculação Mensal")
    {
        var json = await client.JsonAsync(await client.GetAsync("/api/plans"));
        return json.EnumerateArray().Single(p => p.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
    }

    public static async Task<Guid> ModalityIdAsync(ForgeClient client, string name = "Jiu-Jitsu")
    {
        var json = await client.JsonAsync(await client.GetAsync("/api/modalities"));
        return json.EnumerateArray().Single(p => p.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
    }

    public static object StudentPayload(
        string fullName,
        string phone,
        string? email,
        Guid? planId,
        Guid? modalityId,
        int? dueDay,
        bool optIn = true,
        string status = "Active",
        string? graduation = null) => new
    {
        fullName,
        birthDate = (string?)null,
        phone,
        email,
        address = (string?)null,
        guardianName = (string?)null,
        guardianPhone = (string?)null,
        notes = (string?)null,
        whatsAppOptIn = optIn,
        status,
        planId,
        dueDay,
        planStartDate = (string?)null,
        modalities = modalityId is null
            ? Array.Empty<object>()
            : new object[] { new { modalityId, graduation } },
    };

    public static async Task<JsonElement> CreateStudentAsync(
        ForgeClient client,
        string fullName,
        string phone,
        string? email,
        Guid? planId,
        Guid? modalityId,
        int? dueDay = 10,
        bool optIn = true,
        string? graduation = null,
        string status = "Active")
    {
        var response = await client.PostAsync("/api/students", StudentPayload(fullName, phone, email, planId, modalityId, dueDay, optIn, status, graduation));
        await ForgeClient.AssertSuccessAsync(response, "create student");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await client.JsonAsync(response);
    }

    public static async Task<JsonElement> GenerateInvoicesAsync(ForgeClient client, string referenceMonth)
    {
        var response = await client.PostAsync("/api/invoices/generate", new { referenceMonth });
        await ForgeClient.AssertSuccessAsync(response, "generate invoices");
        return await client.JsonAsync(response);
    }

    public static async Task<JsonElement> FindInvoiceAsync(ForgeClient client, Guid studentId, string referenceMonth = DefaultReferenceMonth)
    {
        var response = await client.GetAsync($"/api/invoices?studentId={studentId}&month={referenceMonth}&pageSize=50");
        await ForgeClient.AssertSuccessAsync(response, "find invoice");
        var json = await client.JsonAsync(response);
        Assert.True(json.GetProperty("total").GetInt32() >= 1, $"expected an invoice for {referenceMonth}");
        return json.GetProperty("items")[0].Clone();
    }

    public static async Task<JsonElement> GetInvoiceAsync(ForgeClient client, Guid invoiceId)
    {
        var response = await client.GetAsync($"/api/invoices/{invoiceId}");
        await ForgeClient.AssertSuccessAsync(response, "get invoice");
        return await client.JsonAsync(response);
    }

    public static async Task<(JsonElement Student, JsonElement Invoice, Guid InvoiceId)> CreateStudentWithInvoiceAsync(
        ForgeClient client,
        string fullName = "Aluno Teste",
        string phone = "+5511987650101",
        string? email = "aluno.teste@forge.test",
        int dueDay = 10,
        bool optIn = true,
        string referenceMonth = DefaultReferenceMonth,
        Guid? planId = null,
        Guid? modalityId = null)
    {
        planId ??= await PlanIdAsync(client);
        modalityId ??= await ModalityIdAsync(client);
        var student = await CreateStudentAsync(client, fullName, phone, email, planId, modalityId, dueDay, optIn);
        await GenerateInvoicesAsync(client, referenceMonth);
        var invoice = await FindInvoiceAsync(client, student.GetProperty("id").GetGuid(), referenceMonth);
        return (student, invoice, invoice.GetProperty("id").GetGuid());
    }

    public static object ClassPayload(string name, Guid modalityId, int capacity = 20, int dayOfWeek = 3, string startTime = "19:00", string endTime = "20:00", bool isActive = true) => new
    {
        name,
        modalityId,
        instructorId = (Guid?)null,
        capacity,
        room = "Sala Teste",
        notes = (string?)null,
        isActive,
        schedules = new[] { new { dayOfWeek, startTime, endTime } },
    };

    public static string SignMetaPayload(string rawBody) =>
        "sha256=" + Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(ForgeApiFactory.WhatsAppAppSecret),
            Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();

    public static async Task ConfigurePixAsync(
        ForgeClient admin,
        string keyType = "cnpj",
        string key = "12.345.678/0001-90",
        string holder = "Forge Academia",
        string city = "São Paulo")
    {
        var response = await admin.PutAsync("/api/settings/billing", new
        {
            pixKeyType = keyType,
            pixKey = key,
            pixHolderName = holder,
            pixCity = city,
        });
        await ForgeClient.AssertSuccessAsync(response, "configure pix");
    }

    public static Dictionary<string, string> MetaSignatureHeaders(string? signature) =>
        signature is null ? [] : new Dictionary<string, string> { ["X-Hub-Signature-256"] = signature };

    public static string MetaStatusPayload(string wamid, string status, long timestamp) =>
        $$$"""
        {"object":"whatsapp_business_account","entry":[{"id":"WABA_TEST","changes":[{"field":"messages","value":{"messaging_product":"whatsapp","statuses":[{"id":"{{{wamid}}}","status":"{{{status}}}","timestamp":"{{{timestamp}}}","recipient_id":"5511987650101"}]}}]}]}
        """;

    public static string MetaInboundPayload(string from, string body, string wamid = "wamid.inbound.1") =>
        $$$"""
        {"object":"whatsapp_business_account","entry":[{"id":"WABA_TEST","changes":[{"field":"messages","value":{"messaging_product":"whatsapp","messages":[{"from":"{{{from}}}","id":"{{{wamid}}}","timestamp":"1781092800","type":"text","text":{"body":"{{{body}}}"}}]}}]}]}
        """;
}
