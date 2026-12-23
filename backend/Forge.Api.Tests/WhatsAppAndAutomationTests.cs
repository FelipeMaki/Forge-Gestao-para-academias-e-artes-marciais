using System.Net;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Forge.Api.Tests;

public sealed class WhatsAppAndAutomationTests
{
    private static object ValidSettings(int[]? reminderDays = null, int maxReminders = 3) => new
    {
        enabled = true,
        templateName = "mensalidade_vencida",
        templateLanguage = "pt_BR",
        reminderDays = reminderDays ?? [1, 5, 10],
        maxRemindersPerInvoice = maxReminders,
        sendWindowStart = "09:00",
        sendWindowEnd = "18:00",
        sendWeekdaysOnly = true,
    };

    [Fact]
    public async Task Automatic_reminder_flow_queues_sends_and_tracks_meta_statuses()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var jiuJitsu = await TestData.ModalityIdAsync(admin, "Jiu-Jitsu");

        // 2026-06-10 (Wednesday) 12:00 in São Paulo; due day 5 => 5 days overdue
        var student = await TestData.CreateStudentAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test", planId, jiuJitsu, 5, true);
        await TestData.GenerateInvoicesAsync(admin, "2026-06");
        var invoice = await TestData.FindInvoiceAsync(admin, student.GetProperty("id").GetGuid());
        var invoiceId = invoice.GetProperty("id").GetGuid();
        Assert.Equal(5, invoice.GetProperty("daysOverdue").GetInt32());

        // Settings status never leaks secrets or credential details
        var settingsResponse = await admin.GetAsync("/api/settings/whatsapp");
        await ForgeClient.AssertStatusAsync(settingsResponse, HttpStatusCode.OK, "whatsapp settings");
        var settings = await admin.JsonAsync(settingsResponse);
        Assert.False(settings.GetProperty("enabled").GetBoolean());
        Assert.True(settings.GetProperty("integrationConfigured").GetBoolean());
        Assert.True(settings.GetProperty("paymentsConfigured").GetBoolean());
        Assert.False(settings.TryGetProperty("webhookUrl", out _));
        Assert.False(settings.TryGetProperty("apiVersion", out _));
        Assert.False(settings.TryGetProperty("phoneNumberIdConfigured", out _));
        Assert.False(settings.TryGetProperty("accessTokenConfigured", out _));
        Assert.False(settings.TryGetProperty("appSecretConfigured", out _));
        Assert.False(settings.TryGetProperty("webhookVerifyTokenConfigured", out _));
        Assert.DoesNotContain("test-whatsapp-token", settings.GetRawText());
        Assert.DoesNotContain("test-whatsapp-app-secret", settings.GetRawText());

        // Validation
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/whatsapp", new { enabled = true, templateName = "mensalidade_vencida", templateLanguage = "pt_BR", reminderDays = Array.Empty<int>(), maxRemindersPerInvoice = 3, sendWindowStart = "09:00", sendWindowEnd = "18:00", sendWeekdaysOnly = true }), HttpStatusCode.BadRequest, "no reminder days");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/whatsapp", new { enabled = true, templateName = "Mensalidade Vencida!", templateLanguage = "pt_BR", reminderDays = new[] { 1, 5 }, maxRemindersPerInvoice = 3, sendWindowStart = "09:00", sendWindowEnd = "18:00", sendWeekdaysOnly = true }), HttpStatusCode.BadRequest, "invalid template name");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/whatsapp", new { enabled = true, templateName = "mensalidade_vencida", templateLanguage = "portugues", reminderDays = new[] { 1, 5 }, maxRemindersPerInvoice = 3, sendWindowStart = "09:00", sendWindowEnd = "18:00", sendWeekdaysOnly = true }), HttpStatusCode.BadRequest, "invalid template language");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/whatsapp", new { enabled = true, templateName = "mensalidade_vencida", templateLanguage = "pt_BR", reminderDays = new[] { 1, 5 }, maxRemindersPerInvoice = 3, sendWindowStart = "18:00", sendWindowEnd = "09:00", sendWeekdaysOnly = true }), HttpStatusCode.BadRequest, "inverted send window");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/whatsapp", new { enabled = true, templateName = "mensalidade_vencida", templateLanguage = "pt_BR", reminderDays = new[] { 1, 5 }, maxRemindersPerInvoice = 0, sendWindowStart = "09:00", sendWindowEnd = "18:00", sendWeekdaysOnly = true }), HttpStatusCode.BadRequest, "invalid max reminders");

        var updated = await admin.PutAsync("/api/settings/whatsapp", ValidSettings());
        await ForgeClient.AssertStatusAsync(updated, HttpStatusCode.OK, "enable whatsapp settings");
        var updatedJson = await admin.JsonAsync(updated);
        Assert.True(updatedJson.GetProperty("enabled").GetBoolean());
        Assert.Equal(3, updatedJson.GetProperty("reminderDays").GetArrayLength());

        // Queue automatic reminders (deduplicated) and create checkout
        int queued;
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            queued = await whatsApp.EnqueueAutomaticRemindersAsync();
            var duplicateRun = await whatsApp.EnqueueAutomaticRemindersAsync();
            Assert.Equal(0, duplicateRun);
        }

        Assert.Equal(1, queued);
        Guid messageId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.WhatsAppMessages.SingleAsync();
            Assert.Equal(WhatsAppMessageStatus.Queued, message.Status);
            Assert.Equal(WhatsAppTrigger.Automatic, message.Trigger);
            Assert.Contains("2026-06-05", invoice.GetProperty("dueDate").GetString());
            Assert.Contains(":5:mensalidade_vencida", message.DedupeKey);
            messageId = message.Id;

            var payment = await db.Payments.SingleAsync(p => p.InvoiceId == invoiceId);
            Assert.Equal(PaymentStatus.Pending, payment.Status);
            Assert.Equal(PaymentSource.Online, payment.Source);
            Assert.Equal("chk_test_001", payment.ProviderCheckoutId);
            Assert.False(string.IsNullOrWhiteSpace(payment.PublicToken));
        }

        // Process the outbox queue
        int sent;
        string publicToken;
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            sent = await whatsApp.ProcessQueueAsync();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.WhatsAppMessages.SingleAsync(m => m.Id == messageId);
            Assert.Equal(WhatsAppMessageStatus.Sent, message.Status);
            Assert.NotNull(message.SentAt);
            Assert.Equal("wamid.test.1", message.ProviderMessageId);
            Assert.Equal(1, message.AttemptCount);
            Assert.Null(message.ErrorMessage);

            var payment = await db.Payments.SingleAsync(p => p.InvoiceId == invoiceId);
            publicToken = payment.PublicToken!;
        }

        Assert.Equal(1, sent);
        var sentMessage = Assert.Single(factory.WhatsApp.Sent);
        Assert.Equal("+5511987650101", sentMessage.ToPhone);
        Assert.Equal("mensalidade_vencida", sentMessage.TemplateName);
        Assert.Equal("pt_BR", sentMessage.LanguageCode);
        Assert.Equal(new[] { "Ana", "06/2026", "05/06/2026" }, sentMessage.BodyParameters);
        Assert.Equal(publicToken, sentMessage.ButtonUrlParameter);

        // The URL button parameter resolves to the hosted checkout
        var anonymous = new ForgeClient(factory);
        var payRedirect = await anonymous.GetAsync($"/api/public/pay/{publicToken}");
        await ForgeClient.AssertStatusAsync(payRedirect, HttpStatusCode.Found, "public payment link from reminder");
        Assert.Equal("https://sandbox.asaas.com/checkout/chk_test_001", payRedirect.Headers.Location?.ToString());

        // Meta webhook verification handshake
        var handshake = await anonymous.GetAsync($"/api/webhooks/whatsapp?hub.mode=subscribe&hub.verify_token={ForgeApiFactory.WhatsAppVerifyToken}&hub.challenge=desafio123");
        await ForgeClient.AssertStatusAsync(handshake, HttpStatusCode.OK, "meta verify handshake");
        Assert.Equal("desafio123", await handshake.Content.ReadAsStringAsync());
        await ForgeClient.AssertStatusAsync(await anonymous.GetAsync("/api/webhooks/whatsapp?hub.mode=subscribe&hub.verify_token=errado&hub.challenge=desafio123"), HttpStatusCode.Forbidden, "meta verify wrong token");

        // Status webhooks require a valid HMAC signature
        var webhookClient = new ForgeClient(factory);
        var deliveredBody = TestData.MetaStatusPayload("wamid.test.1", "delivered", 1781092800);
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", deliveredBody), HttpStatusCode.Unauthorized, "meta webhook without signature");
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", deliveredBody, TestData.MetaSignatureHeaders("sha256=deadbeef")), HttpStatusCode.Unauthorized, "meta webhook with bad signature");
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", deliveredBody, TestData.MetaSignatureHeaders("sha1=deadbeef")), HttpStatusCode.Unauthorized, "meta webhook with unsupported signature scheme");

        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", deliveredBody, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(deliveredBody))), HttpStatusCode.OK, "delivered webhook");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.WhatsAppMessages.SingleAsync(m => m.Id == messageId);
            Assert.Equal(WhatsAppMessageStatus.Delivered, message.Status);
            Assert.NotNull(message.DeliveredAt);
            Assert.Equal(1, await db.ProcessedWebhookEvents.CountAsync(e => e.Provider == "WhatsApp"));
        }

        // Replay of the exact same payload is ignored
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", deliveredBody, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(deliveredBody))), HttpStatusCode.OK, "replayed delivered webhook");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.ProcessedWebhookEvents.CountAsync(e => e.Provider == "WhatsApp"));
        }

        var readBody = TestData.MetaStatusPayload("wamid.test.1", "read", 1781092860);
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", readBody, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(readBody))), HttpStatusCode.OK, "read webhook");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.WhatsAppMessages.SingleAsync(m => m.Id == messageId);
            Assert.Equal(WhatsAppMessageStatus.Read, message.Status);
            Assert.NotNull(message.ReadAt);
        }

        // Manual reminder via API (queued, then sent, then failed status with error details)
        var manual = await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder");
        await ForgeClient.AssertStatusAsync(manual, HttpStatusCode.OK, "manual reminder");
        var manualId = (await admin.JsonAsync(manual)).GetProperty("messageId").GetGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            Assert.Equal(1, await whatsApp.ProcessQueueAsync());
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.WhatsAppMessages.SingleAsync(m => m.Id == manualId);
            Assert.Equal(WhatsAppTrigger.Manual, message.Trigger);
            Assert.Equal(WhatsAppMessageStatus.Sent, message.Status);
            Assert.Equal("wamid.test.2", message.ProviderMessageId);
        }

        Assert.Equal(2, factory.WhatsApp.Sent.Count);
        Assert.Equal(publicToken, factory.WhatsApp.Sent[1].ButtonUrlParameter);

        var failedBody = """
        {"object":"whatsapp_business_account","entry":[{"id":"WABA_TEST","changes":[{"field":"messages","value":{"messaging_product":"whatsapp","statuses":[{"id":"wamid.test.2","status":"failed","timestamp":"1781092900","errors":[{"code":131026,"title":"Message undeliverable","message":"Receiver unable to receive","error_data":{"details":"User has not opted in"}}]}]}}]}]}
        """;
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", failedBody, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(failedBody))), HttpStatusCode.OK, "failed status webhook");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.WhatsAppMessages.SingleAsync(m => m.Id == manualId);
            Assert.Equal(WhatsAppMessageStatus.Failed, message.Status);
            Assert.NotNull(message.FailedAt);
            Assert.Contains("Message undeliverable", message.ErrorMessage);
            Assert.Contains("User has not opted in", message.ErrorMessage);
        }

        // Paying the invoice cancels any queued reminder (terminal messages keep their history) and blocks new manual reminders
        var secondManual = await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder");
        await ForgeClient.AssertSuccessAsync(secondManual, "queue second manual reminder");
        var secondManualId = (await admin.JsonAsync(secondManual)).GetProperty("messageId").GetGuid();
        await ForgeClient.AssertSuccessAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = (string?)null }), "pay invoice");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var queuedMessage = await db.WhatsAppMessages.SingleAsync(m => m.Id == secondManualId);
            Assert.Equal(WhatsAppMessageStatus.Cancelled, queuedMessage.Status);
            Assert.NotNull(queuedMessage.CancelledAt);

            var automaticMessage = await db.WhatsAppMessages.SingleAsync(m => m.Id == messageId);
            Assert.Equal(WhatsAppMessageStatus.Read, automaticMessage.Status);
            var failedMessage = await db.WhatsAppMessages.SingleAsync(m => m.Id == manualId);
            Assert.Equal(WhatsAppMessageStatus.Failed, failedMessage.Status);
        }

        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder"), HttpStatusCode.BadRequest, "reminder for paid invoice");

        // Connection test proxies the gateway response
        var connection = await admin.JsonAsync(await admin.PostAsync("/api/settings/whatsapp/test"));
        Assert.True(connection.GetProperty("connected").GetBoolean());
        Assert.Equal("Forge Test", connection.GetProperty("verifiedName").GetString());
    }

    [Fact]
    public async Task Send_window_reminder_cap_and_opt_out_are_enforced()
    {
        using var factory = new ForgeApiFactory();
        // Wednesday 2026-06-10, 12:00 in São Paulo
        factory.Clock.SetLocal(2026, 6, 10, 12, 0);
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var jiuJitsu = await TestData.ModalityIdAsync(admin, "Jiu-Jitsu");

        // Ana is due on the 5th (5 days overdue on Jun 10); Bruno on the 6th (4 days overdue on Jun 10, 5 on Jun 11)
        var student = await TestData.CreateStudentAsync(admin, "Ana Clara Souza", "+5511987650101", "ana@forge.test", planId, jiuJitsu, 5, true);
        var secondStudent = await TestData.CreateStudentAsync(admin, "Bruno Ferreira Lima", "+5511987650102", "bruno@forge.test", planId, jiuJitsu, 6, true);
        await TestData.GenerateInvoicesAsync(admin, "2026-06");
        var invoice = await TestData.FindInvoiceAsync(admin, student.GetProperty("id").GetGuid());
        var invoiceId = invoice.GetProperty("id").GetGuid();
        var brunoInvoice = await TestData.FindInvoiceAsync(admin, secondStudent.GetProperty("id").GetGuid());

        // reminderDays 1,5,6,7 with cap of 2 automatic reminders per invoice
        await ForgeClient.AssertSuccessAsync(await admin.PutAsync("/api/settings/whatsapp", ValidSettings([1, 5, 6, 7], maxReminders: 2)), "configure settings");

        // Wednesday 12:00: only Ana (5 days overdue) is queued. Outside the window the queue is not drained.
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            Assert.Equal(1, await whatsApp.EnqueueAutomaticRemindersAsync());
            factory.Clock.SetLocal(2026, 6, 10, 20, 0);
            Assert.Equal(0, await whatsApp.ProcessQueueAsync());
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var pending = await db.WhatsAppMessages.Where(m => m.Status == WhatsAppMessageStatus.Queued).ToListAsync();
            Assert.Single(pending);
            Assert.Equal(invoiceId, pending[0].InvoiceId);
            Assert.Equal(WhatsAppTrigger.Automatic, pending[0].Trigger);
        }

        // Thursday 09:30 inside the window: Ana's queued reminder is delivered
        factory.Clock.SetLocal(2026, 6, 11, 9, 30);
        using (var scope = factory.Services.CreateScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<WhatsAppService>().ProcessQueueAsync());
        }

        Assert.Single(factory.WhatsApp.Sent);

        // Thursday 12:00: Ana (6 days overdue) gets her second and last reminder; Bruno (5 days overdue) gets his first
        factory.Clock.SetLocal(2026, 6, 11, 12, 0);
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            Assert.Equal(2, await whatsApp.EnqueueAutomaticRemindersAsync());
            Assert.Equal(2, await whatsApp.ProcessQueueAsync());
        }

        Assert.Equal(3, factory.WhatsApp.Sent.Count);

        // Friday 12:00: Ana (7 days overdue) is capped at 2; Bruno (6 days overdue) gets his second reminder
        factory.Clock.SetLocal(2026, 6, 12, 12, 0);
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            Assert.Equal(1, await whatsApp.EnqueueAutomaticRemindersAsync());
            Assert.Equal(1, await whatsApp.ProcessQueueAsync());
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var automatic = await db.WhatsAppMessages.Where(m => m.Trigger == WhatsAppTrigger.Automatic).ToListAsync();
            Assert.Equal(2, automatic.Count(m => m.InvoiceId == invoiceId));
            Assert.Equal(2, automatic.Count(m => m.InvoiceId == brunoInvoice.GetProperty("id").GetGuid()));
            Assert.All(automatic, m => Assert.Equal(WhatsAppMessageStatus.Sent, m.Status));
            Assert.All(automatic, m => Assert.NotNull(m.SentAt));
            Assert.Contains(automatic, m => m.Phone == "+5511987650102" && m.TemplateName == "mensalidade_vencida");
        }

        Assert.Equal(4, factory.WhatsApp.Sent.Count);

        // Weekend is blocked by SendWeekdaysOnly even inside working hours
        factory.Clock.SetLocal(2026, 6, 13, 12, 0);
        using (var scope = factory.Services.CreateScope())
        {
            var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
            var settings = await whatsApp.GetSettingsAsync();
            Assert.False(whatsApp.IsWithinSendWindow(settings));
            settings.SendWeekdaysOnly = false;
            Assert.True(whatsApp.IsWithinSendWindow(settings));
            settings.SendWeekdaysOnly = true;
        }

        // Gateway not configured: manual endpoint returns a clear error
        factory.Clock.SetLocal(2026, 6, 12, 12, 0);
        factory.WhatsApp.IsConfigured = false;
        var unconfigured = await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder");
        await ForgeClient.AssertStatusAsync(unconfigured, HttpStatusCode.BadRequest, "manual reminder without gateway");
        Assert.Contains("não está configurada", (await unconfigured.Content.ReadAsStringAsync()).ToLowerInvariant());
        factory.WhatsApp.IsConfigured = true;

        // Manual reminder for Ana is queued (manual ignores send window and cap), then cancelled by inbound "SAIR"
        var manual = await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder");
        await ForgeClient.AssertStatusAsync(manual, HttpStatusCode.OK, "manual reminder before opt-out");
        var manualId = (await admin.JsonAsync(manual)).GetProperty("messageId").GetGuid();

        var webhookClient = new ForgeClient(factory);
        var inboundOptOut = TestData.MetaInboundPayload("5511987650101", "SAIR");
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", inboundOptOut, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(inboundOptOut))), HttpStatusCode.OK, "inbound SAIR webhook");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ana = await db.Students.SingleAsync(s => s.Id == student.GetProperty("id").GetGuid());
            Assert.False(ana.WhatsAppOptIn);
            Assert.NotNull(ana.WhatsAppOptOutAt);
            var cancelled = await db.WhatsAppMessages.SingleAsync(m => m.Id == manualId);
            Assert.Equal(WhatsAppMessageStatus.Cancelled, cancelled.Status);
            Assert.NotNull(cancelled.CancelledAt);
            Assert.Contains("opt-out", cancelled.ErrorMessage);
            Assert.Contains(await db.AuditLogs.Select(a => a.Action).ToListAsync(), a => a == "whatsapp.opt_out");

            var bruno = await db.Students.SingleAsync(s => s.Id == secondStudent.GetProperty("id").GetGuid());
            Assert.True(bruno.WhatsAppOptIn);
        }

        // After opt-out, neither manual nor automatic reminders are created for Ana
        var blocked = await admin.PostAsync($"/api/invoices/{invoiceId}/whatsapp-reminder");
        await ForgeClient.AssertStatusAsync(blocked, HttpStatusCode.BadRequest, "manual reminder after opt-out");
        Assert.Contains("não autorizou", (await blocked.Content.ReadAsStringAsync()).ToLowerInvariant());

        // Non opt-out text keeps Bruno opted in; "Parar" opts him out
        var ordinary = TestData.MetaInboundPayload("5511987650102", "Obrigado!", "wamid.inbound.2");
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", ordinary, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(ordinary))), HttpStatusCode.OK, "inbound ordinary text");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True((await db.Students.SingleAsync(s => s.Id == secondStudent.GetProperty("id").GetGuid())).WhatsAppOptIn);
        }

        var inboundParar = TestData.MetaInboundPayload("5511987650102", "Parar", "wamid.inbound.3");
        await ForgeClient.AssertStatusAsync(await webhookClient.PostRawAsync("/api/webhooks/whatsapp", inboundParar, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(inboundParar))), HttpStatusCode.OK, "inbound Parar webhook");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False((await db.Students.SingleAsync(s => s.Id == secondStudent.GetProperty("id").GetGuid())).WhatsAppOptIn);
        }
    }

    [Fact]
    public async Task Send_window_respects_hours_and_weekdays()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        using var scope = factory.Services.CreateScope();
        var whatsApp = scope.ServiceProvider.GetRequiredService<WhatsAppService>();
        var settings = await whatsApp.GetSettingsAsync();

        factory.Clock.SetLocal(2026, 6, 10, 12, 0); // Wednesday noon
        Assert.True(whatsApp.IsWithinSendWindow(settings));

        factory.Clock.SetLocal(2026, 6, 10, 9, 0);
        Assert.True(whatsApp.IsWithinSendWindow(settings));

        factory.Clock.SetLocal(2026, 6, 10, 8, 59);
        Assert.False(whatsApp.IsWithinSendWindow(settings));

        factory.Clock.SetLocal(2026, 6, 10, 18, 0);
        Assert.False(whatsApp.IsWithinSendWindow(settings));

        factory.Clock.SetLocal(2026, 6, 13, 12, 0); // Saturday
        Assert.False(whatsApp.IsWithinSendWindow(settings));

        settings.SendWeekdaysOnly = false;
        Assert.True(whatsApp.IsWithinSendWindow(settings));

        factory.Clock.SetLocal(2026, 6, 14, 17, 59); // Sunday
        Assert.True(whatsApp.IsWithinSendWindow(settings));

        // Manual reminder sent outside the window is still processed
        settings.SendWeekdaysOnly = true;
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        factory.Clock.SetLocal(2026, 6, 10, 12, 0);
        var planId = await TestData.PlanIdAsync(admin);
        var jiuJitsu = await TestData.ModalityIdAsync(admin, "Jiu-Jitsu");
        var student = await TestData.CreateStudentAsync(admin, "Aluno Noturno", "+5511987650199", "noturno@forge.test", planId, jiuJitsu, 5, true);
        await TestData.GenerateInvoicesAsync(admin, "2026-06");
        var invoice = await TestData.FindInvoiceAsync(admin, student.GetProperty("id").GetGuid());
        factory.Clock.SetLocal(2026, 6, 13, 22, 0); // Saturday night
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoice.GetProperty("id").GetGuid()}/whatsapp-reminder"), HttpStatusCode.OK, "manual reminder outside window");
        using (var innerScope = factory.Services.CreateScope())
        {
            Assert.Equal(1, await innerScope.ServiceProvider.GetRequiredService<WhatsAppService>().ProcessQueueAsync());
        }

        Assert.Single(factory.WhatsApp.Sent);
    }
}
