using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.Payments;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Services;

public sealed class BillingException(string message) : Exception(message);

public sealed class BillingService(
    AppDbContext db,
    IPaymentGateway gateway,
    PaymentOptions paymentOptions,
    IAppClock clock,
    AuditService audit,
    ILogger<BillingService> logger)
{
    public async Task<InvoiceGenerationResult> GenerateInvoicesAsync(string referenceMonth, CancellationToken ct = default)
    {
        if (!Input.IsValidReferenceMonth(referenceMonth))
        {
            throw new BillingException("Informe um mês de referência válido no formato AAAA-MM.");
        }

        var subscriptions = await db.Subscriptions
            .Include(s => s.Student)
            .Include(s => s.Plan)
            .Where(s => s.Status == SubscriptionStatus.Active && s.Student.Status == StudentStatus.Active)
            .ToListAsync(ct);

        var existing = await db.Invoices
            .Where(i => i.ReferenceMonth == referenceMonth)
            .Select(i => i.StudentId)
            .ToListAsync(ct);
        var existingSet = existing.ToHashSet();

        var created = 0;
        var skipped = 0;
        foreach (var subscription in subscriptions)
        {
            if (existingSet.Contains(subscription.StudentId))
            {
                skipped++;
                continue;
            }

            db.Invoices.Add(new Invoice
            {
                StudentId = subscription.StudentId,
                SubscriptionId = subscription.Id,
                PlanName = subscription.PlanName,
                ReferenceMonth = referenceMonth,
                DueDate = Input.DueDateFor(referenceMonth, subscription.DueDay),
                Amount = subscription.MonthlyPrice,
                Status = InvoiceStatus.Pending,
                CreatedAt = clock.UtcNow,
            });
            created++;
        }

        if (created > 0)
        {
            audit.Add(db, "invoice.generate_month", "Invoice", referenceMonth, new { referenceMonth, created, skipped });
            await db.SaveChangesAsync(ct);
        }

        return new InvoiceGenerationResult(referenceMonth, created, skipped, created + skipped);
    }

    public async Task<Payment> CreateOrReplaceCheckoutAsync(Invoice invoice, Student student, Guid? userId, CancellationToken ct = default)
    {
        if (invoice.Status != InvoiceStatus.Pending)
        {
            throw new BillingException("Somente mensalidades pendentes podem gerar cobrança online.");
        }

        if (!gateway.IsConfigured)
        {
            throw new BillingException(
                "A integração de pagamentos ainda não está configurada. Preencha ASAAS_API_KEY e ASAAS_BASE_URL no ambiente.");
        }

        var previous = await db.Payments
            .Where(p => p.InvoiceId == invoice.Id && p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending)
            .ToListAsync(ct);
        foreach (var old in previous)
        {
            await TryCancelRemoteCheckoutAsync(old, ct);
            old.Status = PaymentStatus.Cancelled;
            old.Notes = "Substituída por uma nova cobrança.";
        }

        var request = new CheckoutRequest(
            invoice.Id,
            invoice.Amount,
            invoice.DueDate,
            $"Mensalidade {invoice.PlanName}",
            student.FullName,
            student.Email,
            student.Phone,
            Input.FormatReferenceMonth(invoice.ReferenceMonth));

        CheckoutResult result;
        try
        {
            result = await gateway.CreateCheckoutAsync(request, ct);
        }
        catch (PaymentGatewayException ex)
        {
            throw new BillingException(ex.Message);
        }

        var payment = new Payment
        {
            InvoiceId = invoice.Id,
            Amount = invoice.Amount,
            Method = PaymentMethod.Online,
            Source = PaymentSource.Online,
            Status = PaymentStatus.Pending,
            Provider = result.Provider,
            ProviderCheckoutId = result.CheckoutId,
            CheckoutUrl = result.CheckoutUrl,
            PublicToken = CreatePublicToken(),
            ExpiresAt = result.ExpiresAt,
            CreatedAt = clock.UtcNow,
            CreatedByUserId = userId,
            RawData = result.RawJson,
        };
        db.Payments.Add(payment);
        audit.Add(db, "payment.checkout_created", "Invoice", invoice.Id, new { paymentId = payment.Id, provider = result.Provider, amount = payment.Amount });
        await db.SaveChangesAsync(ct);
        return payment;
    }

    public async Task<Payment> EnsureActiveCheckoutAsync(Invoice invoice, Student student, Guid? userId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var pending = await db.Payments
            .Where(p => p.InvoiceId == invoice.Id && p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);

        var active = pending.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p.CheckoutUrl) &&
            !string.IsNullOrWhiteSpace(p.PublicToken) &&
            (p.ExpiresAt is null || p.ExpiresAt > now.AddMinutes(1)));
        if (active is not null)
        {
            return active;
        }

        foreach (var stale in pending)
        {
            await TryCancelRemoteCheckoutAsync(stale, ct);
            stale.Status = PaymentStatus.Cancelled;
            stale.Notes = "Cobrança expirada ou substituída.";
        }

        if (pending.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return await CreateOrReplaceCheckoutAsync(invoice, student, userId, ct);
    }

    public async Task<Payment?> SyncPaymentAsync(Guid paymentId, CancellationToken ct = default)
    {
        var payment = await db.Payments.Include(p => p.Invoice).ThenInclude(i => i.Student)
            .FirstOrDefaultAsync(p => p.Id == paymentId, ct);
        if (payment is null)
        {
            return null;
        }

        if (payment.Status != PaymentStatus.Pending || payment.Source != PaymentSource.Online || string.IsNullOrWhiteSpace(payment.ProviderCheckoutId))
        {
            return payment;
        }

        if (!gateway.IsConfigured)
        {
            throw new BillingException("A integração de pagamentos não está configurada.");
        }

        CheckoutStatusResult status;
        try
        {
            status = await gateway.GetCheckoutStatusAsync(payment.ProviderCheckoutId, ct);
        }
        catch (PaymentGatewayException ex)
        {
            throw new BillingException(ex.Message);
        }

        await ApplyGatewayStatusAsync(payment, status, ct);
        return payment;
    }

    public async Task<bool> ProcessAsaasWebhookAsync(string? tokenHeader, string rawBody, CancellationToken ct = default)
    {
        if (!IsValidAsaasToken(tokenHeader))
        {
            throw new UnauthorizedAccessException("Token de webhook inválido.");
        }

        using var document = JsonDocument.Parse(rawBody);
        var root = document.RootElement;
        var eventType = GetString(root, "event") ?? "unknown";
        var eventId = GetString(root, "id") ?? ComputeSha256(rawBody);

        if (await db.ProcessedWebhookEvents.AnyAsync(e => e.Provider == "Asaas" && e.EventId == eventId, ct))
        {
            return true;
        }

        var now = clock.UtcNow;
        string? checkoutId = null;
        string? paymentId = null;
        string? externalReference = null;

        if (root.TryGetProperty("checkout", out var checkout) && checkout.ValueKind == JsonValueKind.Object)
        {
            checkoutId = GetString(checkout, "id");
            externalReference = GetString(checkout, "externalReference");
            paymentId = ExtractPaymentId(checkout, out var paidAmount, out var paidAt);
            var payment = await FindPendingOnlinePaymentAsync(invoiceId: ParseGuid(externalReference), checkoutId: checkoutId, ct);
            if (payment is not null)
            {
                var normalized = eventType.ToUpperInvariant();
                if (normalized == "CHECKOUT_PAID")
                {
                    await MarkConfirmedAsync(payment, paidAt, paidAmount, paymentId, sanitize(checkout), ct);
                }
                else if (normalized is "CHECKOUT_CANCELED" or "CHECKOUT_CANCELLED" or "CHECKOUT_EXPIRED")
                {
                    if (payment.Status == PaymentStatus.Pending)
                    {
                        payment.Status = PaymentStatus.Cancelled;
                        payment.Notes = normalized == "CHECKOUT_EXPIRED" ? "Checkout expirado." : "Checkout cancelado.";
                        audit.AddSystem(db, "payment.checkout_closed", "Payment", payment.Id, new { eventType });
                    }
                }
            }
        }
        else if (root.TryGetProperty("payment", out var paymentElement) && paymentElement.ValueKind == JsonValueKind.Object)
        {
            paymentId = GetString(paymentElement, "id");
            externalReference = GetString(paymentElement, "externalReference");
            var normalized = eventType.ToUpperInvariant();
            var invoiceId = ParseGuid(externalReference);
            if (normalized is "PAYMENT_RECEIVED" or "PAYMENT_CONFIRMED")
            {
                var amount = GetDecimal(paymentElement, "value");
                var paidAt = ParseDate(GetString(paymentElement, "paymentDate") ?? GetString(paymentElement, "confirmedDate") ?? GetString(paymentElement, "clientPaymentDate"));
                var payment = await FindPendingOnlinePaymentAsync(invoiceId, checkoutId: null, ct, providerPaymentId: paymentId);
                if (payment is null && invoiceId is not null)
                {
                    // Payment created/received events may arrive after CHECKOUT_PAID already closed the loop.
                    var alreadyPaid = await db.Invoices.AnyAsync(i => i.Id == invoiceId && i.Status == InvoiceStatus.Paid, ct);
                    if (!alreadyPaid)
                    {
                        payment = await FindPendingOnlinePaymentAsync(invoiceId, checkoutId: null, ct);
                    }
                }

                if (payment is not null)
                {
                    await MarkConfirmedAsync(payment, paidAt, amount, paymentId, sanitize(paymentElement), ct);
                }
            }
            else if (normalized == "PAYMENT_REFUNDED")
            {
                var payment = await db.Payments.Include(p => p.Invoice)
                    .FirstOrDefaultAsync(p => p.ProviderPaymentId == paymentId || (p.InvoiceId == invoiceId && p.Status == PaymentStatus.Confirmed), ct);
                if (payment is not null)
                {
                    await ApplyRefundLocallyAsync(payment, ct);
                }
            }
            else if (normalized is "PAYMENT_DELETED" or "PAYMENT_CANCELLED")
            {
                var payment = await FindPendingOnlinePaymentAsync(invoiceId, null, ct);
                if (payment is not null)
                {
                    payment.Status = PaymentStatus.Cancelled;
                    payment.Notes = "Cobrança cancelada no provedor.";
                    audit.AddSystem(db, "payment.cancelled_remote", "Payment", payment.Id, new { eventType });
                }
            }
        }

        var sanitizedPayload = JsonSerializer.Serialize(new { eventType, checkoutId, paymentId, externalReference });
        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
        {
            Provider = "Asaas",
            EventId = eventId,
            EventType = eventType,
            Payload = sanitizedPayload,
            ReceivedAt = now,
            ProcessedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Evento de webhook Asaas {EventId} já processado ou conflito de concorrência.", eventId);
            return true;
        }

        return true;
    }

    public async Task ReconcilePendingPaymentsAsync(CancellationToken ct = default)
    {
        if (!gateway.IsConfigured)
        {
            return;
        }

        var threshold = clock.UtcNow.AddMinutes(-1);
        var pending = await db.Payments
            .Include(p => p.Invoice).ThenInclude(i => i.Student)
            .Where(p => p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending &&
                        p.ProviderCheckoutId != null && p.CreatedAt <= threshold)
            .OrderBy(p => p.CreatedAt)
            .Take(40)
            .ToListAsync(ct);

        foreach (var payment in pending)
        {
            try
            {
                var status = await gateway.GetCheckoutStatusAsync(payment.ProviderCheckoutId!, ct);
                await ApplyGatewayStatusAsync(payment, status, ct);
            }
            catch (PaymentGatewayException ex)
            {
                logger.LogWarning("Falha ao conciliar pagamento {PaymentId}: {Message}", payment.Id, ex.Message);
            }
        }
    }

    public async Task RecordManualPaymentAsync(
        Invoice invoice,
        PaymentMethod method,
        DateOnly? paidDate,
        string? notes,
        CancellationToken ct = default)
    {
        if (invoice.Status != InvoiceStatus.Pending)
        {
            throw new BillingException("Somente mensalidades pendentes podem receber pagamento.");
        }

        if (method is PaymentMethod.Online || method is PaymentMethod.Pix or PaymentMethod.CreditCard or PaymentMethod.Boleto)
        {
            throw new BillingException("Para pagamentos online, utilize a cobrança integrada. Selecione a forma presencial correta.");
        }

        if (!Enum.IsDefined(method))
        {
            throw new BillingException("Forma de pagamento inválida.");
        }

        var paidAt = paidDate is null
            ? clock.UtcNow
            : new DateTimeOffset(paidDate.Value.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

        var pendingOnline = await db.Payments
            .Where(p => p.InvoiceId == invoice.Id && p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending)
            .ToListAsync(ct);
        foreach (var pending in pendingOnline)
        {
            await TryCancelRemoteCheckoutAsync(pending, ct);
            pending.Status = PaymentStatus.Cancelled;
            pending.Notes = "Mensalidade paga presencialmente.";
        }

        var payment = new Payment
        {
            InvoiceId = invoice.Id,
            Amount = invoice.Amount,
            Method = method,
            Source = PaymentSource.Manual,
            Status = PaymentStatus.Confirmed,
            PaidAt = paidAt,
            CreatedAt = clock.UtcNow,
            Notes = Input.Clean(notes),
        };
        db.Payments.Add(payment);
        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = paidAt;
        invoice.PaymentMethod = method;
        if (!string.IsNullOrWhiteSpace(notes))
        {
            invoice.Notes = Input.Clean(notes);
        }

        await CancelQueuedMessagesAsync(invoice.Id, ct);
        audit.Add(db, "payment.manual_confirmed", "Invoice", invoice.Id, new { paymentId = payment.Id, method = method.ToString(), amount = payment.Amount });
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelInvoiceAsync(Invoice invoice, CancellationToken ct = default)
    {
        if (invoice.Status != InvoiceStatus.Pending)
        {
            throw new BillingException("Somente mensalidades pendentes podem ser canceladas.");
        }

        var pending = await db.Payments
            .Where(p => p.InvoiceId == invoice.Id && p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending)
            .ToListAsync(ct);
        foreach (var payment in pending)
        {
            await TryCancelRemoteCheckoutAsync(payment, ct);
            payment.Status = PaymentStatus.Cancelled;
            payment.Notes = "Mensalidade cancelada.";
        }

        invoice.Status = InvoiceStatus.Cancelled;
        await CancelQueuedMessagesAsync(invoice.Id, ct);
        audit.Add(db, "invoice.cancel", "Invoice", invoice.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task RefundPaymentAsync(Payment payment, CancellationToken ct = default)
    {
        if (payment.Status != PaymentStatus.Confirmed)
        {
            throw new BillingException("Somente pagamentos confirmados podem ser estornados.");
        }

        if (payment.Source == PaymentSource.Online)
        {
            if (!gateway.IsConfigured)
            {
                throw new BillingException("A integração de pagamentos não está configurada.");
            }

            try
            {
                await gateway.RefundPaymentAsync(payment.ProviderPaymentId ?? string.Empty, ct);
            }
            catch (PaymentGatewayException ex)
            {
                throw new BillingException(ex.Message);
            }
        }

        await ApplyRefundLocallyAsync(payment, ct);
        await db.SaveChangesAsync(ct);
    }

    public bool IsValidAsaasToken(string? tokenHeader)
    {
        var expected = paymentOptions.AsaasWebhookToken;
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(tokenHeader))
        {
            return false;
        }

        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(tokenHeader);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private async Task ApplyGatewayStatusAsync(Payment payment, CheckoutStatusResult status, CancellationToken ct)
    {
        switch (status.Status)
        {
            case GatewayCheckoutStatus.Paid:
                await MarkConfirmedAsync(payment, status.PaidAt, status.PaidAmount, status.PaymentId, status.RawJson, ct);
                break;
            case GatewayCheckoutStatus.Cancelled:
            case GatewayCheckoutStatus.Expired:
                if (payment.Status == PaymentStatus.Pending)
                {
                    payment.Status = PaymentStatus.Cancelled;
                    payment.Notes = status.Status == GatewayCheckoutStatus.Expired ? "Checkout expirado." : "Checkout cancelado.";
                    audit.AddSystem(db, "payment.checkout_closed", "Payment", payment.Id, new { status = status.Status.ToString() });
                    await db.SaveChangesAsync(ct);
                }

                break;
        }
    }

    private async Task MarkConfirmedAsync(
        Payment payment,
        DateTimeOffset? paidAt,
        decimal? paidAmount,
        string? providerPaymentId,
        string? rawJson,
        CancellationToken ct)
    {
        if (payment.Status == PaymentStatus.Confirmed)
        {
            return;
        }

        var invoice = payment.Invoice;
        var confirmedAt = paidAt ?? clock.UtcNow;
        payment.Status = PaymentStatus.Confirmed;
        payment.PaidAt = confirmedAt;
        payment.ProviderPaymentId = string.IsNullOrWhiteSpace(providerPaymentId) ? payment.ProviderPaymentId : providerPaymentId;
        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            payment.RawData = rawJson.Length > 20000 ? rawJson[..20000] : rawJson;
        }

        if (paidAmount is not null && paidAmount.Value > 0 && paidAmount.Value != payment.Amount)
        {
            payment.Notes = $"Valor confirmado pelo provedor: {paidAmount.Value.ToString("C", CultureInfo.GetCultureInfo("pt-BR"))}.";
        }

        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = confirmedAt;
        invoice.PaymentMethod = PaymentMethod.Online;

        var otherPending = await db.Payments
            .Where(p => p.InvoiceId == invoice.Id && p.Id != payment.Id && p.Status == PaymentStatus.Pending)
            .ToListAsync(ct);
        foreach (var other in otherPending)
        {
            other.Status = PaymentStatus.Cancelled;
            other.Notes = "Outra cobrança da mesma mensalidade foi confirmada.";
        }

        await CancelQueuedMessagesAsync(invoice.Id, ct);
        audit.AddSystem(db, "payment.online_confirmed", "Invoice", invoice.Id, new
        {
            paymentId = payment.Id,
            provider = payment.Provider,
            paidAmount = paidAmount ?? payment.Amount,
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyRefundLocallyAsync(Payment payment, CancellationToken ct)
    {
        payment.Status = PaymentStatus.Refunded;
        var invoice = payment.Invoice;
        var stillPaid = await db.Payments.AnyAsync(p => p.InvoiceId == invoice.Id && p.Id != payment.Id && p.Status == PaymentStatus.Confirmed, ct);
        if (!stillPaid && invoice.Status == InvoiceStatus.Paid)
        {
            invoice.Status = InvoiceStatus.Pending;
            invoice.PaidAt = null;
            invoice.PaymentMethod = null;
        }

        audit.AddSystem(db, "payment.refund", "Invoice", invoice.Id, new { paymentId = payment.Id, amount = payment.Amount, source = payment.Source.ToString() });
    }

    private async Task<Payment?> FindPendingOnlinePaymentAsync(Guid? invoiceId, string? checkoutId, CancellationToken ct, string? providerPaymentId = null)
    {
        var query = db.Payments.Include(p => p.Invoice).AsQueryable();
        if (!string.IsNullOrWhiteSpace(checkoutId))
        {
            var byCheckout = await query.FirstOrDefaultAsync(p => p.ProviderCheckoutId == checkoutId && p.Source == PaymentSource.Online, ct);
            if (byCheckout is not null)
            {
                return byCheckout;
            }
        }

        if (invoiceId is not null)
        {
            if (!string.IsNullOrWhiteSpace(providerPaymentId))
            {
                var byProviderPayment = await query.FirstOrDefaultAsync(p => p.ProviderPaymentId == providerPaymentId, ct);
                if (byProviderPayment is not null)
                {
                    return byProviderPayment;
                }
            }

            return await query
                .Where(p => p.InvoiceId == invoiceId && p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending)
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefaultAsync(ct);
        }

        return null;
    }

    private async Task CancelQueuedMessagesAsync(Guid invoiceId, CancellationToken ct)
    {
        var messages = await db.WhatsAppMessages
            .Where(m => m.InvoiceId == invoiceId && m.Status == WhatsAppMessageStatus.Queued)
            .ToListAsync(ct);
        foreach (var message in messages)
        {
            message.Status = WhatsAppMessageStatus.Cancelled;
            message.CancelledAt = clock.UtcNow;
        }
    }

    private async Task TryCancelRemoteCheckoutAsync(Payment payment, CancellationToken ct)
    {
        if (!gateway.IsConfigured || string.IsNullOrWhiteSpace(payment.ProviderCheckoutId))
        {
            return;
        }

        try
        {
            await gateway.CancelCheckoutAsync(payment.ProviderCheckoutId, ct);
        }
        catch (PaymentGatewayException ex)
        {
            logger.LogWarning("Não foi possível cancelar o checkout {CheckoutId} no provedor: {Message}", payment.ProviderCheckoutId, ex.Message);
        }
    }

    private static string CreatePublicToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? ExtractPaymentId(JsonElement element, out decimal? amount, out DateTimeOffset? paidAt)
    {
        amount = null;
        paidAt = null;
        if (!element.TryGetProperty("payment", out var payment))
        {
            return null;
        }

        if (payment.ValueKind == JsonValueKind.String)
        {
            return payment.GetString();
        }

        if (payment.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        amount = GetDecimal(payment, "value") ?? GetDecimal(payment, "netValue");
        paidAt = ParseDate(GetString(payment, "paymentDate") ?? GetString(payment, "confirmedDate") ?? GetString(payment, "clientPaymentDate"));
        return GetString(payment, "id");
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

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

    private static Guid? ParseGuid(string? value) => Guid.TryParse(value, out var id) ? id : null;

    private static string ComputeSha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string sanitize(JsonElement element) => element.GetRawText();
}

public sealed record InvoiceGenerationResult(string ReferenceMonth, int Created, int Skipped, int Eligible);
