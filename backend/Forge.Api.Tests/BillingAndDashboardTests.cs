using System.Net;
using System.Text;
using System.Text.Json;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Forge.Api.Tests;

public sealed class BillingAndDashboardTests
{
    [Fact]
    public async Task Invoice_generation_is_idempotent_and_manual_payment_rules_apply()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var (_, invoice, invoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test", 10);

        Assert.Equal("Pending", invoice.GetProperty("status").GetString());
        Assert.Equal("2026-06-10", invoice.GetProperty("dueDate").GetString());
        Assert.Equal(129.90m, invoice.GetProperty("amount").GetDecimal());
        Assert.Equal(0, invoice.GetProperty("daysOverdue").GetInt32());
        Assert.False(invoice.TryGetProperty("activeCheckout", out _));

        var detailBeforePayment = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.False(detailBeforePayment.GetProperty("pixConfigured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, detailBeforePayment.GetProperty("pix").ValueKind);

        var again = await TestData.GenerateInvoicesAsync(admin, "2026-06");
        Assert.Equal(0, again.GetProperty("created").GetInt32());
        Assert.Equal(1, again.GetProperty("skipped").GetInt32());
        Assert.Equal(1, again.GetProperty("eligible").GetInt32());

        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/invoices/generate", new { referenceMonth = "2026-13" }), HttpStatusCode.BadRequest, "invalid reference month");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/invoices/generate", new { referenceMonth = "junho" }), HttpStatusCode.BadRequest, "non-numeric reference month");

        // The payment method is mandatory and must be one of the accepted in-person methods.
        var missingMethod = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { paidDate = "2026-06-10", notes = (string?)null });
        await ForgeClient.AssertStatusAsync(missingMethod, HttpStatusCode.BadRequest, "manual payment without method");
        Assert.Contains("Selecione a forma de pagamento", await missingMethod.Content.ReadAsStringAsync());

        foreach (var method in new[] { "Boleto", "Online", "CardInPerson" })
        {
            var rejected = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method, paidDate = "2026-06-10", notes = (string?)null });
            await ForgeClient.AssertStatusAsync(rejected, HttpStatusCode.BadRequest, $"removed payment method {method}");
        }

        foreach (var method in new[] { 0, 3, 6, 8, 99 })
        {
            var rejected = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method, paidDate = "2026-06-10", notes = (string?)null });
            await ForgeClient.AssertStatusAsync(rejected, HttpStatusCode.BadRequest, $"invalid payment method number {method}");
        }

        var future = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-12", notes = (string?)null });
        await ForgeClient.AssertStatusAsync(future, HttpStatusCode.BadRequest, "payment date in the future");

        var paid = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = "Recebido no balcão" });
        await ForgeClient.AssertStatusAsync(paid, HttpStatusCode.OK, "manual cash payment");
        var paidJson = await admin.JsonAsync(paid);
        Assert.Equal("Paid", paidJson.GetProperty("status").GetString());
        Assert.Equal("Cash", paidJson.GetProperty("paymentMethod").GetString());
        Assert.Equal("Cash", paidJson.GetProperty("confirmedPayment").GetProperty("method").GetString());
        Assert.False(paidJson.GetProperty("confirmedPayment").TryGetProperty("source", out _));
        Assert.False(paidJson.GetProperty("confirmedPayment").TryGetProperty("providerPaymentId", out _));
        Assert.Equal(1, paidJson.GetProperty("payments").GetArrayLength());
        Assert.Equal("Confirmed", paidJson.GetProperty("payments")[0].GetProperty("status").GetString());
        Assert.False(paidJson.GetProperty("payments")[0].TryGetProperty("source", out _));
        Assert.False(paidJson.GetProperty("payments")[0].TryGetProperty("provider", out _));
        Assert.False(paidJson.GetProperty("payments")[0].TryGetProperty("checkoutUrl", out _));

        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = (string?)null }), HttpStatusCode.BadRequest, "paying an already paid invoice");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/cancel"), HttpStatusCode.BadRequest, "cancelling a paid invoice");

        var summary = await admin.JsonAsync(await admin.GetAsync("/api/invoices/summary"));
        Assert.Equal(0, summary.GetProperty("totalOpen").GetInt32());
        Assert.Equal(0, summary.GetProperty("overdueCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("paidThisMonthCount").GetInt32());
        Assert.Equal(129.90m, summary.GetProperty("paidThisMonthAmount").GetDecimal());

        // Overdue invoice for a second student
        var (_, overdueInvoice, _) = await TestData.CreateStudentWithInvoiceAsync(admin, "Bruno Ferreira Lima", "+5511987650102", "bruno@forge.test", 5);
        Assert.Equal("Overdue", overdueInvoice.GetProperty("status").GetString());
        Assert.Equal(5, overdueInvoice.GetProperty("daysOverdue").GetInt32());

        var summaryWithOverdue = await admin.JsonAsync(await admin.GetAsync("/api/invoices/summary"));
        Assert.Equal(1, summaryWithOverdue.GetProperty("totalOpen").GetInt32());
        Assert.Equal(1, summaryWithOverdue.GetProperty("overdueCount").GetInt32());
        Assert.Equal(129.90m, summaryWithOverdue.GetProperty("overdueAmount").GetDecimal());

        var overdueList = await admin.JsonAsync(await admin.GetAsync("/api/invoices?status=overdue"));
        Assert.Equal(1, overdueList.GetProperty("total").GetInt32());
        Assert.Equal("Bruno Ferreira Lima", overdueList.GetProperty("items")[0].GetProperty("studentName").GetString());
        var pendingList = await admin.JsonAsync(await admin.GetAsync("/api/invoices?status=pending"));
        Assert.Equal(0, pendingList.GetProperty("total").GetInt32());
        var bySearch = await admin.JsonAsync(await admin.GetAsync("/api/invoices?search=bruno"));
        Assert.Equal(1, bySearch.GetProperty("total").GetInt32());

        // Admin undo reopens the invoice and marks the payment as Refunded (shown as "Desfeito" in the UI).
        var confirmedPaymentId = paidJson.GetProperty("confirmedPayment").GetProperty("id").GetGuid();
        var undo = await admin.PostAsync($"/api/payments/{confirmedPaymentId}/undo");
        await ForgeClient.AssertStatusAsync(undo, HttpStatusCode.OK, "undo manual payment");
        var undone = await admin.JsonAsync(undo);
        Assert.Equal("Pending", undone.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, undone.GetProperty("paymentMethod").ValueKind);
        Assert.Equal(JsonValueKind.Null, undone.GetProperty("paidAt").ValueKind);
        Assert.Equal("Refunded", undone.GetProperty("payments")[0].GetProperty("status").GetString());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var actions = await db.AuditLogs.Select(a => a.Action).ToListAsync();
            Assert.Contains("payment.manual_confirmed", actions);
            Assert.Contains("payment.undo", actions);
        }

        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{confirmedPaymentId}/undo"), HttpStatusCode.BadRequest, "undoing an already undone payment");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{Guid.NewGuid()}/undo"), HttpStatusCode.NotFound, "undoing an unknown payment");

        // Every accepted in-person method can be recorded and undone.
        foreach (var method in new[] { "Cash", "Pix", "CreditCard", "DebitCard", "BankTransfer", "Other" })
        {
            var repay = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method, paidDate = (string?)null, notes = (string?)null });
            await ForgeClient.AssertStatusAsync(repay, HttpStatusCode.OK, $"paying reopened invoice with {method}");
            var repayJson = await admin.JsonAsync(repay);
            Assert.Equal("Paid", repayJson.GetProperty("status").GetString());
            Assert.Equal(method, repayJson.GetProperty("paymentMethod").GetString());
            Assert.Equal(method, repayJson.GetProperty("confirmedPayment").GetProperty("method").GetString());

            var paymentId = repayJson.GetProperty("confirmedPayment").GetProperty("id").GetGuid();
            var undoPayment = await admin.PostAsync($"/api/payments/{paymentId}/undo");
            await ForgeClient.AssertStatusAsync(undoPayment, HttpStatusCode.OK, $"undoing {method} payment");
            var reopened = await admin.JsonAsync(undoPayment);
            Assert.Equal("Pending", reopened.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, reopened.GetProperty("paymentMethod").ValueKind);
        }

        var finalPay = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Pix", paidDate = "2026-06-10", notes = "PIX confirmado no extrato" });
        await ForgeClient.AssertStatusAsync(finalPay, HttpStatusCode.OK, "final payment");
        Assert.Equal("Paid", (await admin.JsonAsync(finalPay)).GetProperty("status").GetString());
        await ForgeClient.AssertStatusAsync(await admin.GetAsync($"/api/invoices/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "unknown invoice");
    }

    [Fact]
    public async Task Pix_settings_validate_keys_and_invoice_detail_exposes_local_qr_code()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var (_, _, invoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test");

        var initial = await admin.JsonAsync(await admin.GetAsync("/api/settings/billing"));
        Assert.False(initial.GetProperty("configured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("pixKeyType").ValueKind);
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("preview").ValueKind);
        Assert.False(initial.TryGetProperty("asaasApiKey", out _));

        var before = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.False(before.GetProperty("pixConfigured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("pix").ValueKind);

        async Task PutBilling(object payload, HttpStatusCode expected, string context) =>
            await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/billing", payload), expected, context);

        await PutBilling(new { pixKeyType = "iban", pixKey = "x", pixHolderName = "Forge", pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "invalid pix key type");
        await PutBilling(new { pixKeyType = "cpf", pixKey = "123", pixHolderName = "Forge", pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "invalid cpf key");
        await PutBilling(new { pixKeyType = "cnpj", pixKey = "123", pixHolderName = "Forge", pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "invalid cnpj key");
        await PutBilling(new { pixKeyType = "email", pixKey = "invalido", pixHolderName = "Forge", pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "invalid email key");
        await PutBilling(new { pixKeyType = "phone", pixKey = "123", pixHolderName = "Forge", pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "invalid phone key");
        await PutBilling(new { pixKeyType = "random", pixKey = "curto", pixHolderName = "Forge", pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "invalid random key");
        const string sampleCpf = "123.456.789-09";
        await PutBilling(new { pixKeyType = "cpf", pixKey = sampleCpf, pixHolderName = (string?)null, pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "missing holder");
        await PutBilling(new { pixKeyType = "cpf", pixKey = sampleCpf, pixHolderName = "Forge", pixCity = (string?)null }, HttpStatusCode.BadRequest, "missing city");
        await PutBilling(new { pixKeyType = "cpf", pixKey = sampleCpf, pixHolderName = new string('h', 61), pixCity = "São Paulo" }, HttpStatusCode.BadRequest, "holder too long");
        await PutBilling(new { pixKeyType = "cpf", pixKey = sampleCpf, pixHolderName = "Forge", pixCity = new string('c', 41) }, HttpStatusCode.BadRequest, "city too long");

        // Clearing all fields disables Pix.
        await PutBilling(new { pixKeyType = (string?)null, pixKey = (string?)null, pixHolderName = (string?)null, pixCity = (string?)null }, HttpStatusCode.OK, "clear pix settings");

        await TestData.ConfigurePixAsync(admin, "cpf", sampleCpf, "Forge Academia", "São Paulo");
        var configuredResponse = await admin.GetAsync("/api/settings/billing");
        await ForgeClient.AssertStatusAsync(configuredResponse, HttpStatusCode.OK, "get billing settings");
        var configured = await admin.JsonAsync(configuredResponse);
        Assert.True(configured.GetProperty("configured").GetBoolean());
        Assert.Equal("cpf", configured.GetProperty("pixKeyType").GetString());
        Assert.Equal("12345678909", configured.GetProperty("pixKey").GetString());
        Assert.Equal("Forge Academia", configured.GetProperty("pixHolderName").GetString());
        Assert.Equal("São Paulo", configured.GetProperty("pixCity").GetString());
        var preview = configured.GetProperty("preview");
        var previewPayload = preview.GetProperty("payload").GetString()!;
        Assert.StartsWith("000201", previewPayload);
        Assert.Contains("12345678909", previewPayload);
        Assert.StartsWith("data:image/png;base64,", preview.GetProperty("qrCodeDataUrl").GetString());
        Assert.True(Convert.FromBase64String(preview.GetProperty("qrCodeDataUrl").GetString()!["data:image/png;base64,".Length..]).Length > 100);

        var detailResponse = await admin.GetAsync($"/api/invoices/{invoiceId}");
        await ForgeClient.AssertStatusAsync(detailResponse, HttpStatusCode.OK, "invoice detail with pix");
        var detail = await admin.JsonAsync(detailResponse);
        Assert.True(detail.GetProperty("pixConfigured").GetBoolean());
        var pix = detail.GetProperty("pix");
        var payload = pix.GetProperty("payload").GetString()!;
        Assert.StartsWith("000201", payload);
        Assert.Contains("br.gov.bcb.pix", payload);
        Assert.Contains("12345678909", payload);
        Assert.Contains("5406129.90", payload);
        Assert.Contains("FORGE" + invoiceId.ToString("N")[..20].ToUpperInvariant(), payload);
        Assert.EndsWith("6304", payload[..^4]);
        Assert.Equal(payload[^4..], Crc16(payload[..^4]).ToString("X4"));
        var png = Convert.FromBase64String(pix.GetProperty("qrCodeDataUrl").GetString()!["data:image/png;base64,".Length..]);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);

        // Paid invoices no longer expose a Pix QR code.
        await ForgeClient.AssertSuccessAsync(
            await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Pix", paidDate = "2026-06-10", notes = (string?)null }),
            "pay invoice with pix");
        var paidDetail = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.Equal("Paid", paidDetail.GetProperty("status").GetString());
        Assert.True(paidDetail.GetProperty("pixConfigured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, paidDetail.GetProperty("pix").ValueKind);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Contains(await db.AuditLogs.Select(a => a.Action).ToListAsync(), a => a == "settings.billing_update");
    }

    private static ushort Crc16(string value)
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
    public async Task Reception_can_record_payments_but_only_admin_can_undo_or_cancel()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        const string receptionEmail = "recepcao.financeiro@forge.test";
        const string receptionPassword = "Recepcao@Forge2026!";
        await ForgeClient.AssertSuccessAsync(await admin.PostAsync("/api/users", new { fullName = "Recepção Financeiro", email = receptionEmail, password = receptionPassword, role = "Reception" }), "create reception");
        var reception = await new ForgeClient(factory).LoginReceptionAsync(receptionEmail, receptionPassword);
        await ForgeClient.AssertSuccessAsync(
            await reception.PostAsync("/api/auth/change-password", new { currentPassword = receptionPassword, newPassword = "Recepcao@Forge2026!Nova" }),
            "reception changes initial password");

        var (_, _, invoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test");

        // Reception cannot manage billing settings or WhatsApp automation.
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/settings/billing"), HttpStatusCode.Forbidden, "reception reads billing settings");
        await ForgeClient.AssertStatusAsync(await reception.PutAsync("/api/settings/billing", new { pixKeyType = "cpf", pixKey = "12345678909", pixHolderName = "Forge", pixCity = "São Paulo" }), HttpStatusCode.Forbidden, "reception updates billing settings");
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/settings/whatsapp"), HttpStatusCode.Forbidden, "reception reads whatsapp settings");

        // Payment method is still mandatory for reception.
        await ForgeClient.AssertStatusAsync(await reception.PostAsync($"/api/invoices/{invoiceId}/pay", new { paidDate = "2026-06-10", notes = (string?)null }), HttpStatusCode.BadRequest, "reception payment without method");

        var paid = await reception.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = "Recebido na recepção" });
        await ForgeClient.AssertStatusAsync(paid, HttpStatusCode.OK, "reception records payment");
        var paidJson = await reception.JsonAsync(paid);
        Assert.Equal("Paid", paidJson.GetProperty("status").GetString());
        var paymentId = paidJson.GetProperty("confirmedPayment").GetProperty("id").GetGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId);
            var receptionUser = await db.Users.AsNoTracking().SingleAsync(u => u.Email == receptionEmail);
            Assert.Equal(receptionUser.Id, payment.CreatedByUserId);
            Assert.Equal(PaymentMethod.Cash, payment.Method);
        }

        // Reception cannot undo payments or cancel invoices; admin can.
        await ForgeClient.AssertStatusAsync(await reception.PostAsync($"/api/payments/{paymentId}/undo"), HttpStatusCode.Forbidden, "reception undo");
        await ForgeClient.AssertStatusAsync(await reception.PostAsync($"/api/invoices/{invoiceId}/cancel"), HttpStatusCode.Forbidden, "reception cancel");

        var undo = await admin.PostAsync($"/api/payments/{paymentId}/undo");
        await ForgeClient.AssertStatusAsync(undo, HttpStatusCode.OK, "admin undo payment");
        Assert.Equal("Pending", (await admin.JsonAsync(undo)).GetProperty("status").GetString());

        var paidAgain = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "CreditCard", paidDate = "2026-06-10", notes = (string?)null });
        await ForgeClient.AssertStatusAsync(paidAgain, HttpStatusCode.OK, "admin records payment");
        var secondPaymentId = (await admin.JsonAsync(paidAgain)).GetProperty("confirmedPayment").GetProperty("id").GetGuid();
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{secondPaymentId}/undo"), HttpStatusCode.OK, "admin undo second payment");

        var cancelled = await admin.PostAsync($"/api/invoices/{invoiceId}/cancel");
        await ForgeClient.AssertStatusAsync(cancelled, HttpStatusCode.OK, "admin cancels invoice");
        var cancelledJson = await admin.JsonAsync(cancelled);
        Assert.Equal("Cancelled", cancelledJson.GetProperty("status").GetString());
        Assert.All(cancelledJson.GetProperty("payments").EnumerateArray(), p => Assert.Equal("Refunded", p.GetProperty("status").GetString()));

        var cancelledList = await admin.JsonAsync(await admin.GetAsync("/api/invoices?status=cancelled"));
        Assert.Equal(1, cancelledList.GetProperty("total").GetInt32());
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = (string?)null }), HttpStatusCode.BadRequest, "paying a cancelled invoice");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/cancel"), HttpStatusCode.BadRequest, "cancelling twice");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{Guid.NewGuid()}/cancel"), HttpStatusCode.NotFound, "cancelling unknown invoice");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var actions = await db.AuditLogs.Select(a => a.Action).ToListAsync();
            Assert.Contains("payment.undo", actions);
            Assert.Contains("invoice.cancel", actions);
        }
    }

    [Fact]
    public async Task Dashboard_aggregates_students_revenue_overdue_invoices_and_today_classes()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var muayThai = await TestData.ModalityIdAsync(admin, "Muay Thai");

        // 2026-06-10 is a Wednesday (dayOfWeek = 3)
        var classResponse = await admin.PostAsync("/api/classes", TestData.ClassPayload("Muay Thai Quarta", muayThai, 12, 3, "19:00", "20:00"));
        await ForgeClient.AssertSuccessAsync(classResponse, "create class");
        var classId = (await admin.JsonAsync(classResponse)).GetProperty("id").GetGuid();

        var ana = await TestData.CreateStudentAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test", planId, muayThai, 10);
        var bruno = await TestData.CreateStudentAsync(admin, "Bruno Ferreira Lima", "+5511987650102", "bruno@forge.test", planId, muayThai, 5);
        await TestData.GenerateInvoicesAsync(admin, "2026-06");
        var anaInvoice = await TestData.FindInvoiceAsync(admin, ana.GetProperty("id").GetGuid());
        var brunoInvoice = await TestData.FindInvoiceAsync(admin, bruno.GetProperty("id").GetGuid());
        await ForgeClient.AssertSuccessAsync(await admin.PostAsync($"/api/invoices/{anaInvoice.GetProperty("id").GetGuid()}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = (string?)null }), "pay Ana invoice");
        await ForgeClient.AssertSuccessAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = ana.GetProperty("id").GetGuid() }), "enroll Ana");

        var dashboardResponse = await admin.GetAsync("/api/dashboard");
        await ForgeClient.AssertStatusAsync(dashboardResponse, HttpStatusCode.OK, "dashboard");
        var dashboard = await admin.JsonAsync(dashboardResponse);

        Assert.Equal("2026-06-10", dashboard.GetProperty("today").GetString());
        Assert.Equal(2, dashboard.GetProperty("activeStudents").GetInt32());
        Assert.Equal(1, dashboard.GetProperty("activeClasses").GetInt32());
        Assert.Equal(129.90m, dashboard.GetProperty("receivedThisMonth").GetDecimal());
        Assert.Equal(1, dashboard.GetProperty("overdueCount").GetInt32());
        Assert.Equal(129.90m, dashboard.GetProperty("overdueAmount").GetDecimal());

        var monthlyRevenue = dashboard.GetProperty("monthlyRevenue");
        Assert.Equal(6, monthlyRevenue.GetArrayLength());
        Assert.Equal("2026-01", monthlyRevenue[0].GetProperty("month").GetString());
        Assert.Equal("2026-06", monthlyRevenue[5].GetProperty("month").GetString());
        Assert.Equal(129.90m, monthlyRevenue[5].GetProperty("received").GetDecimal());
        Assert.Equal(0m, monthlyRevenue[4].GetProperty("received").GetDecimal());

        var todaysClasses = dashboard.GetProperty("todaysClasses");
        Assert.Equal(1, todaysClasses.GetArrayLength());
        Assert.Equal("Muay Thai Quarta", todaysClasses[0].GetProperty("name").GetString());
        Assert.Equal("19:00", todaysClasses[0].GetProperty("startTime").GetString());
        Assert.Equal(1, todaysClasses[0].GetProperty("enrolledCount").GetInt32());
        Assert.Equal("Muay Thai", todaysClasses[0].GetProperty("modalityName").GetString());

        var recentPayments = dashboard.GetProperty("recentPayments");
        Assert.Equal(1, recentPayments.GetArrayLength());
        Assert.Equal("Ana Clara Souza", recentPayments[0].GetProperty("studentName").GetString());
        Assert.Equal(129.90m, recentPayments[0].GetProperty("amount").GetDecimal());
        Assert.False(recentPayments[0].TryGetProperty("source", out _));

        var overdueInvoices = dashboard.GetProperty("overdueInvoices");
        Assert.Equal(1, overdueInvoices.GetArrayLength());
        Assert.Equal("Bruno Ferreira Lima", overdueInvoices[0].GetProperty("studentName").GetString());
        Assert.Equal(5, overdueInvoices[0].GetProperty("daysOverdue").GetInt32());
        Assert.Equal(brunoInvoice.GetProperty("id").GetGuid(), overdueInvoices[0].GetProperty("id").GetGuid());

        Assert.Equal(0, dashboard.GetProperty("whatsApp").GetProperty("remindersThisMonth").GetInt32());
        Assert.False(dashboard.GetProperty("whatsApp").GetProperty("configured").GetBoolean());

        await TestData.ConfigurePixAsync(admin);
        var configured = await admin.JsonAsync(await admin.GetAsync("/api/dashboard"));
        Assert.True(configured.GetProperty("whatsApp").GetProperty("configured").GetBoolean());
    }
}
