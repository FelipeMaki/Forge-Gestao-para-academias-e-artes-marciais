using System.Net;
using System.Text.Json;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Integrations.Payments;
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

        var again = await TestData.GenerateInvoicesAsync(admin, "2026-06");
        Assert.Equal(0, again.GetProperty("created").GetInt32());
        Assert.Equal(1, again.GetProperty("skipped").GetInt32());
        Assert.Equal(1, again.GetProperty("eligible").GetInt32());

        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/invoices/generate", new { referenceMonth = "2026-13" }), HttpStatusCode.BadRequest, "invalid reference month");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/invoices/generate", new { referenceMonth = "junho" }), HttpStatusCode.BadRequest, "non-numeric reference month");

        // Manual endpoint must reject online-only methods
        foreach (var method in new[] { "Pix", "CreditCard", "Boleto", "Online" })
        {
            var rejected = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method, paidDate = "2026-06-10", notes = (string?)null });
            await ForgeClient.AssertStatusAsync(rejected, HttpStatusCode.BadRequest, $"manual payment with {method}");
        }

        var future = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-12", notes = (string?)null });
        await ForgeClient.AssertStatusAsync(future, HttpStatusCode.BadRequest, "payment date in the future");

        var paid = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = "Recebido no balcão" });
        await ForgeClient.AssertStatusAsync(paid, HttpStatusCode.OK, "manual cash payment");
        var paidJson = await admin.JsonAsync(paid);
        Assert.Equal("Paid", paidJson.GetProperty("status").GetString());
        Assert.Equal("Cash", paidJson.GetProperty("paymentMethod").GetString());
        Assert.Equal("Manual", paidJson.GetProperty("confirmedPayment").GetProperty("source").GetString());
        Assert.Equal(1, paidJson.GetProperty("payments").GetArrayLength());
        Assert.Equal("Confirmed", paidJson.GetProperty("payments")[0].GetProperty("status").GetString());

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

        // Refund a manual payment: no remote call, invoice reopens
        var confirmedPaymentId = paidJson.GetProperty("confirmedPayment").GetProperty("id").GetGuid();
        var refund = await admin.PostAsync($"/api/payments/{confirmedPaymentId}/refund");
        await ForgeClient.AssertStatusAsync(refund, HttpStatusCode.OK, "refund manual payment");
        var refunded = await admin.JsonAsync(refund);
        Assert.Equal("Pending", refunded.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, refunded.GetProperty("paymentMethod").ValueKind);
        Assert.Equal("Refunded", refunded.GetProperty("payments")[0].GetProperty("status").GetString());
        Assert.Empty(factory.Payments.RefundedPayments);

        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{confirmedPaymentId}/refund"), HttpStatusCode.BadRequest, "refunding an already refunded payment");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{Guid.NewGuid()}/refund"), HttpStatusCode.NotFound, "refunding unknown payment");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{Guid.NewGuid()}/sync"), HttpStatusCode.NotFound, "syncing unknown payment");

        var repaid = await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "CardInPerson", paidDate = (string?)null, notes = (string?)null });
        await ForgeClient.AssertStatusAsync(repaid, HttpStatusCode.OK, "repaying reopened invoice");
        Assert.Equal("Paid", (await admin.JsonAsync(repaid)).GetProperty("status").GetString());
        await ForgeClient.AssertStatusAsync(await admin.GetAsync($"/api/invoices/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "unknown invoice");
    }

    [Fact]
    public async Task Online_checkout_generates_public_short_link_and_replaces_previous_checkout()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var (_, _, invoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test");

        var first = await admin.PostAsync($"/api/invoices/{invoiceId}/checkout");
        await ForgeClient.AssertStatusAsync(first, HttpStatusCode.OK, "create first checkout");
        var firstJson = await admin.JsonAsync(first);
        Assert.Equal("Asaas", firstJson.GetProperty("provider").GetString());
        Assert.Equal("Pending", firstJson.GetProperty("status").GetString());
        Assert.Equal("https://sandbox.asaas.com/checkout/chk_test_001", firstJson.GetProperty("checkoutUrl").GetString());
        var firstPublicUrl = firstJson.GetProperty("publicUrl").GetString()!;
        Assert.StartsWith("http://localhost:8080/api/public/pay/", firstPublicUrl);

        var anonymous = new ForgeClient(factory);
        var redirect = await anonymous.GetAsync(new Uri(firstPublicUrl).PathAndQuery);
        await ForgeClient.AssertStatusAsync(redirect, HttpStatusCode.Found, "public pay redirect");
        Assert.Equal("https://sandbox.asaas.com/checkout/chk_test_001", redirect.Headers.Location?.ToString());

        // Generating a new checkout cancels the previous one and invalidates its public link
        var second = await admin.JsonAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/checkout"));
        Assert.Equal("https://sandbox.asaas.com/checkout/chk_test_002", second.GetProperty("checkoutUrl").GetString());
        Assert.Contains("chk_test_001", factory.Payments.CancelledCheckouts);

        var oldLink = await anonymous.GetAsync(new Uri(firstPublicUrl).PathAndQuery);
        await ForgeClient.AssertStatusAsync(oldLink, HttpStatusCode.NotFound, "old public link after replacement");

        var secondPublicPath = new Uri(second.GetProperty("publicUrl").GetString()!).PathAndQuery;
        var secondRedirect = await anonymous.GetAsync(secondPublicPath);
        await ForgeClient.AssertStatusAsync(secondRedirect, HttpStatusCode.Found, "second public pay redirect");
        Assert.Equal("https://sandbox.asaas.com/checkout/chk_test_002", secondRedirect.Headers.Location?.ToString());

        await ForgeClient.AssertStatusAsync(await anonymous.GetAsync("/api/public/pay/token-que-nao-existe-123456"), HttpStatusCode.NotFound, "unknown public token");

        var detail = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.Equal("chk_test_002", detail.GetProperty("activeCheckout").GetProperty("checkoutId").GetString());
        Assert.Equal(2, detail.GetProperty("payments").GetArrayLength());
        var statuses = detail.GetProperty("payments").EnumerateArray().Select(p => p.GetProperty("status").GetString()).ToList();
        Assert.Contains("Pending", statuses);
        Assert.Contains("Cancelled", statuses);

        // Expired checkout link is no longer honored
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = await db.Payments.SingleAsync(p => p.ProviderCheckoutId == "chk_test_002");
            payment.ExpiresAt = factory.Clock.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        await ForgeClient.AssertStatusAsync(await anonymous.GetAsync(secondPublicPath), HttpStatusCode.NotFound, "expired public link");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/checkout"), HttpStatusCode.OK, "fresh checkout after expiry");
        Assert.Equal("chk_test_003", (await TestData.GetInvoiceAsync(admin, invoiceId)).GetProperty("activeCheckout").GetProperty("checkoutId").GetString());

        // Pay the invoice manually: pending online checkout is cancelled remotely
        await ForgeClient.AssertSuccessAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = (string?)null }), "manual payment cancels checkout");
        Assert.Contains("chk_test_003", factory.Payments.CancelledCheckouts);
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/checkout"), HttpStatusCode.BadRequest, "checkout for paid invoice");

        // Unconfigured gateway is reported clearly
        var (_, _, otherInvoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Bruno Ferreira Lima", "+5511987650102", "bruno@forge.test", 10);
        factory.Payments.IsConfigured = false;
        var unavailable = await admin.PostAsync($"/api/invoices/{otherInvoiceId}/checkout");
        await ForgeClient.AssertStatusAsync(unavailable, HttpStatusCode.BadRequest, "checkout without gateway");
        Assert.Contains("não está configurada", (await unavailable.Content.ReadAsStringAsync()).ToLowerInvariant());
        factory.Payments.IsConfigured = true;
    }

    [Fact]
    public async Task Asaas_webhooks_are_authenticated_idempotent_and_refunds_reopen_invoices()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var (_, _, invoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test");
        var customer = new ForgeClient(factory);

        var checkout = await admin.JsonAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/checkout"));
        var checkoutId = checkout.GetProperty("checkoutId").GetString()!;

        // Queue a reminder that must be cancelled once the invoice is paid
        var reminder = await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder");
        await ForgeClient.AssertStatusAsync(reminder, HttpStatusCode.OK, "queue manual reminder");
        Assert.Equal("Queued", (await TestData.GetInvoiceAsync(admin, invoiceId)).GetProperty("whatsAppMessages")[0].GetProperty("status").GetString());

        var paidEvent = """
        {"id":"evt_001","event":"CHECKOUT_PAID","checkout":{"id":"__CHECKOUT__","externalReference":"__INVOICE__","payment":{"id":"pay_123","value":129.90,"paymentDate":"2026-06-10"}}}
        """.Replace("__CHECKOUT__", checkoutId).Replace("__INVOICE__", invoiceId.ToString());

        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", paidEvent), HttpStatusCode.Unauthorized, "webhook without token");
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", paidEvent, TestData.AsaasHeaders("wrong-token")), HttpStatusCode.Unauthorized, "webhook with wrong token");
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", "{not-json", TestData.AsaasHeaders()), HttpStatusCode.BadRequest, "webhook with invalid JSON");

        var accepted = await customer.PostRawAsync("/api/webhooks/payments/asaas", paidEvent, TestData.AsaasHeaders());
        await ForgeClient.AssertStatusAsync(accepted, HttpStatusCode.OK, "valid CHECKOUT_PAID webhook");
        Assert.True((await customer.JsonAsync(accepted)).GetProperty("received").GetBoolean());

        var detail = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.Equal("Paid", detail.GetProperty("status").GetString());
        Assert.Equal("Online", detail.GetProperty("paymentMethod").GetString());
        Assert.Equal("pay_123", detail.GetProperty("confirmedPayment").GetProperty("providerPaymentId").GetString());
        Assert.Equal("Online", detail.GetProperty("confirmedPayment").GetProperty("source").GetString());
        Assert.Equal("Cancelled", detail.GetProperty("whatsAppMessages")[0].GetProperty("status").GetString());
        Assert.Equal(1, detail.GetProperty("payments").EnumerateArray().Count(p => p.GetProperty("status").GetString() == "Confirmed"));

        // Exact replay is ignored
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", paidEvent, TestData.AsaasHeaders()), HttpStatusCode.OK, "replayed webhook");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.ProcessedWebhookEvents.CountAsync(e => e.Provider == "Asaas"));
            Assert.Equal(1, await db.Payments.CountAsync(p => p.InvoiceId == invoiceId && p.Status == PaymentStatus.Confirmed));
            Assert.Contains(await db.AuditLogs.Select(a => a.Action).ToListAsync(), a => a == "payment.online_confirmed");
        }

        // Different event id for the same paid checkout is also idempotent on business state
        var duplicatePaid = paidEvent.Replace("evt_001", "evt_002");
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", duplicatePaid, TestData.AsaasHeaders()), HttpStatusCode.OK, "duplicate paid webhook with new event id");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.ProcessedWebhookEvents.CountAsync(e => e.Provider == "Asaas"));
            Assert.Equal(1, await db.Payments.CountAsync(p => p.InvoiceId == invoiceId && p.Status == PaymentStatus.Confirmed));
        }

        // Refund webhook reopens the invoice
        var refundEvent = """
        {"id":"evt_003","event":"PAYMENT_REFUNDED","payment":{"id":"pay_123","externalReference":"__INVOICE__"}}
        """.Replace("__INVOICE__", invoiceId.ToString());
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", refundEvent, TestData.AsaasHeaders()), HttpStatusCode.OK, "refund webhook");
        var afterRefund = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.Equal("Pending", afterRefund.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, afterRefund.GetProperty("paidAt").ValueKind);
        Assert.All(afterRefund.GetProperty("payments").EnumerateArray(), p => Assert.Equal("Refunded", p.GetProperty("status").GetString()));

        // Invoice can be settled offline after the refund
        await ForgeClient.AssertSuccessAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "BankTransfer", paidDate = "2026-06-10", notes = "PIX manual" }), "pay after refund");
        Assert.Equal("Paid", (await TestData.GetInvoiceAsync(admin, invoiceId)).GetProperty("status").GetString());

        // PAYMENT_RECEIVED event confirms a pending online payment even without a checkout event
        var (_, _, secondInvoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Bruno Ferreira Lima", "+5511987650102", "bruno@forge.test", 10);
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{secondInvoiceId}/checkout"), HttpStatusCode.OK, "second invoice checkout");
        var receivedEvent = """
        {"id":"evt_004","event":"PAYMENT_RECEIVED","payment":{"id":"pay_456","externalReference":"__INVOICE__","value":129.90,"paymentDate":"2026-06-10"}}
        """.Replace("__INVOICE__", secondInvoiceId.ToString());
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", receivedEvent, TestData.AsaasHeaders()), HttpStatusCode.OK, "PAYMENT_RECEIVED webhook");
        var secondDetail = await TestData.GetInvoiceAsync(admin, secondInvoiceId);
        Assert.Equal("Paid", secondDetail.GetProperty("status").GetString());
        Assert.Equal("pay_456", secondDetail.GetProperty("confirmedPayment").GetProperty("providerPaymentId").GetString());

        // Checkout expired event only closes the pending payment
        var (_, _, thirdInvoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Carla Mendes Rocha", "+5511987650103", "carla@forge.test", 10);
        var thirdCheckout = await admin.JsonAsync(await admin.PostAsync($"/api/invoices/{thirdInvoiceId}/checkout"));
        var expiredEvent = """
        {"id":"evt_005","event":"CHECKOUT_EXPIRED","checkout":{"id":"__CHECKOUT__","externalReference":"__INVOICE__"}}
        """.Replace("__CHECKOUT__", thirdCheckout.GetProperty("checkoutId").GetString()!).Replace("__INVOICE__", thirdInvoiceId.ToString());
        await ForgeClient.AssertStatusAsync(await customer.PostRawAsync("/api/webhooks/payments/asaas", expiredEvent, TestData.AsaasHeaders()), HttpStatusCode.OK, "CHECKOUT_EXPIRED webhook");
        var thirdDetail = await TestData.GetInvoiceAsync(admin, thirdInvoiceId);
        Assert.Equal("Pending", thirdDetail.GetProperty("status").GetString());
        Assert.Equal("Cancelled", thirdDetail.GetProperty("payments")[0].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, thirdDetail.GetProperty("activeCheckout").ValueKind);
    }

    [Fact]
    public async Task Reception_cannot_cancel_or_refund_while_admin_can_and_reconciliation_confirms_payments()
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

        // Reception can create checkouts
        var checkout = await reception.PostAsync($"/api/invoices/{invoiceId}/checkout");
        await ForgeClient.AssertStatusAsync(checkout, HttpStatusCode.OK, "reception creates checkout");
        var checkoutId = (await reception.JsonAsync(checkout)).GetProperty("checkoutId").GetString()!;
        var paymentId = (await reception.JsonAsync(checkout)).GetProperty("paymentId").GetGuid();

        // Reconciliation picks up a paid status from the provider
        factory.Payments.StatusQueue.Enqueue(new CheckoutStatusResult(
            GatewayCheckoutStatus.Paid, "pay_recon_1", 129.90m, factory.Clock.UtcNow, "{\"status\":\"PAID\"}"));
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddMinutes(2);

        using (var scope = factory.Services.CreateScope())
        {
            var billing = scope.ServiceProvider.GetRequiredService<BillingService>();
            await billing.ReconcilePendingPaymentsAsync();
        }

        var reconciled = await TestData.GetInvoiceAsync(admin, invoiceId);
        Assert.Equal("Paid", reconciled.GetProperty("status").GetString());
        Assert.Equal("Online", reconciled.GetProperty("paymentMethod").GetString());
        Assert.Equal("pay_recon_1", reconciled.GetProperty("confirmedPayment").GetProperty("providerPaymentId").GetString());

        // Reception cannot refund or cancel; admin can
        await ForgeClient.AssertStatusAsync(await reception.PostAsync($"/api/payments/{paymentId}/refund"), HttpStatusCode.Forbidden, "reception refund");
        await ForgeClient.AssertStatusAsync(await reception.PostAsync($"/api/invoices/{invoiceId}/cancel"), HttpStatusCode.Forbidden, "reception cancel");

        var refund = await admin.PostAsync($"/api/payments/{paymentId}/refund");
        await ForgeClient.AssertStatusAsync(refund, HttpStatusCode.OK, "admin refunds online payment");
        Assert.Equal("Pending", (await admin.JsonAsync(refund)).GetProperty("status").GetString());
        Assert.Contains("pay_recon_1", factory.Payments.RefundedPayments);

        // Sync endpoint refreshes a single payment from the provider
        var secondCheckout = await admin.JsonAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/checkout"));
        Assert.NotEqual(checkoutId, secondCheckout.GetProperty("checkoutId").GetString());
        factory.Payments.StatusResult = new CheckoutStatusResult(GatewayCheckoutStatus.Pending, null, null, null, "{}");
        await ForgeClient.AssertStatusAsync(await reception.PostAsync($"/api/payments/{secondCheckout.GetProperty("paymentId").GetGuid()}/sync"), HttpStatusCode.OK, "reception syncs payment");
        Assert.Equal("Pending", (await TestData.GetInvoiceAsync(admin, invoiceId)).GetProperty("status").GetString());

        // Cancel by admin closes local and remote checkout
        var cancelled = await admin.PostAsync($"/api/invoices/{invoiceId}/cancel");
        await ForgeClient.AssertStatusAsync(cancelled, HttpStatusCode.OK, "admin cancels invoice");
        var cancelledJson = await admin.JsonAsync(cancelled);
        Assert.Equal("Cancelled", cancelledJson.GetProperty("status").GetString());
        Assert.Contains(secondCheckout.GetProperty("checkoutId").GetString()!, factory.Payments.CancelledCheckouts);
        Assert.Contains(cancelledJson.GetProperty("payments").EnumerateArray(), p => p.GetProperty("status").GetString() == "Cancelled");

        var cancelledList = await admin.JsonAsync(await admin.GetAsync("/api/invoices?status=cancelled"));
        Assert.Equal(1, cancelledList.GetProperty("total").GetInt32());
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = (string?)null }), HttpStatusCode.BadRequest, "paying a cancelled invoice");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/checkout"), HttpStatusCode.BadRequest, "checkout for cancelled invoice");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/cancel"), HttpStatusCode.BadRequest, "cancelling twice");

        // Reconcile cancelled checkout result leaves invoice pending
        var (_, _, thirdInvoiceId) = await TestData.CreateStudentWithInvoiceAsync(admin, "Bruno Ferreira Lima", "+5511987650102", "bruno@forge.test", 10);
        var thirdCheckout = await admin.JsonAsync(await admin.PostAsync($"/api/invoices/{thirdInvoiceId}/checkout"));
        factory.Payments.StatusQueue.Enqueue(new CheckoutStatusResult(GatewayCheckoutStatus.Cancelled, null, null, null, "{}"));
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddMinutes(2);
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<BillingService>().ReconcilePendingPaymentsAsync();
        }

        var thirdDetail = await TestData.GetInvoiceAsync(admin, thirdInvoiceId);
        Assert.Equal("Pending", thirdDetail.GetProperty("status").GetString());
        Assert.Equal("Cancelled", thirdDetail.GetProperty("payments")[0].GetProperty("status").GetString());
        Assert.Equal(thirdCheckout.GetProperty("paymentId").GetGuid(), thirdDetail.GetProperty("payments")[0].GetProperty("id").GetGuid());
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

        var overdueInvoices = dashboard.GetProperty("overdueInvoices");
        Assert.Equal(1, overdueInvoices.GetArrayLength());
        Assert.Equal("Bruno Ferreira Lima", overdueInvoices[0].GetProperty("studentName").GetString());
        Assert.Equal(5, overdueInvoices[0].GetProperty("daysOverdue").GetInt32());
        Assert.Equal(brunoInvoice.GetProperty("id").GetGuid(), overdueInvoices[0].GetProperty("id").GetGuid());

        Assert.Equal(0, dashboard.GetProperty("whatsApp").GetProperty("remindersThisMonth").GetInt32());
    }
}
