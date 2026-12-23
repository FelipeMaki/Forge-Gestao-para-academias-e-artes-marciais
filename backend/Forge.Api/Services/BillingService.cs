using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Services;

public sealed class BillingException(string message) : Exception(message);

public sealed class BillingService(
    AppDbContext db,
    IAppClock clock,
    AuditService audit)
{
    public static readonly IReadOnlyList<PaymentMethod> AcceptedPaymentMethods =
    [
        PaymentMethod.Cash,
        PaymentMethod.Pix,
        PaymentMethod.CreditCard,
        PaymentMethod.DebitCard,
        PaymentMethod.BankTransfer,
        PaymentMethod.Other,
    ];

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

    public async Task RecordManualPaymentAsync(
        Invoice invoice,
        PaymentMethod method,
        DateOnly? paidDate,
        string? notes,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (invoice.Status != InvoiceStatus.Pending)
        {
            throw new BillingException("Somente mensalidades pendentes podem receber pagamento.");
        }

        if (!Enum.IsDefined(method) || !AcceptedPaymentMethods.Contains(method))
        {
            throw new BillingException("Selecione a forma de pagamento.");
        }

        var paidAt = paidDate is null
            ? clock.UtcNow
            : new DateTimeOffset(paidDate.Value.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

        var payment = new Payment
        {
            InvoiceId = invoice.Id,
            Amount = invoice.Amount,
            Method = method,
            Status = PaymentStatus.Confirmed,
            PaidAt = paidAt,
            CreatedAt = clock.UtcNow,
            CreatedByUserId = userId,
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
        audit.Add(db, "payment.manual_confirmed", "Invoice", invoice.Id, new
        {
            paymentId = payment.Id,
            method = method.ToString(),
            amount = payment.Amount,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelInvoiceAsync(Invoice invoice, CancellationToken ct = default)
    {
        if (invoice.Status != InvoiceStatus.Pending)
        {
            throw new BillingException("Somente mensalidades pendentes podem ser canceladas.");
        }

        invoice.Status = InvoiceStatus.Cancelled;
        await CancelQueuedMessagesAsync(invoice.Id, ct);
        audit.Add(db, "invoice.cancel", "Invoice", invoice.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task UndoPaymentAsync(Payment payment, CancellationToken ct = default)
    {
        if (payment.Status != PaymentStatus.Confirmed)
        {
            throw new BillingException("Somente pagamentos confirmados podem ser desfeitos.");
        }

        var invoice = payment.Invoice ?? await db.Invoices.FirstAsync(i => i.Id == payment.InvoiceId, ct);
        payment.Status = PaymentStatus.Refunded;

        var hasOtherConfirmed = await db.Payments.AnyAsync(
            p => p.InvoiceId == invoice.Id && p.Id != payment.Id && p.Status == PaymentStatus.Confirmed, ct);
        if (!hasOtherConfirmed && invoice.Status == InvoiceStatus.Paid)
        {
            invoice.Status = InvoiceStatus.Pending;
            invoice.PaidAt = null;
            invoice.PaymentMethod = null;
        }

        audit.Add(db, "payment.undo", "Invoice", invoice.Id, new
        {
            paymentId = payment.Id,
            amount = payment.Amount,
            method = payment.Method.ToString(),
        });
        await db.SaveChangesAsync(ct);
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
}

public sealed record InvoiceGenerationResult(string ReferenceMonth, int Created, int Skipped, int Eligible);
