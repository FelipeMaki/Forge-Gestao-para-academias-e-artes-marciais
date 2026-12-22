using System.Security.Claims;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Billing;

public sealed record GenerateInvoicesRequest(string ReferenceMonth);
public sealed record PayInvoiceRequest(PaymentMethod Method, DateOnly? PaidDate, string? Notes);

public static class InvoiceEndpoints
{
    public static IEndpointRouteBuilder MapBillingEndpoints(this IEndpointRouteBuilder app)
    {
        var invoices = app.MapGroup("/api/invoices").WithTags("Mensalidades").RequireAuthorization();

        invoices.MapGet("", async (
            AppDbContext db,
            IAppClock clock,
            AppOptions appOptions,
            string? search,
            string? status,
            string? month,
            Guid? studentId,
            int? page,
            int? pageSize) =>
        {
            var today = clock.Today;
            var now = clock.UtcNow;
            var query = db.Invoices.AsNoTracking()
                .Include(i => i.Student)
                .Include(i => i.Payments)
                .Include(i => i.WhatsAppMessages)
                .AsSplitQuery()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                var digits = Input.Digits(search);
                query = query.Where(i => i.Student.FullName.ToLower().Contains(term) ||
                                         (digits.Length >= 3 && i.Student.Phone.Contains(digits)));
            }

            if (!string.IsNullOrWhiteSpace(month))
            {
                var reference = month.Trim();
                query = query.Where(i => i.ReferenceMonth == reference);
            }

            if (studentId is not null)
            {
                query = query.Where(i => i.StudentId == studentId);
            }

            var normalizedStatus = status?.Trim().ToLowerInvariant();
            query = normalizedStatus switch
            {
                "pending" => query.Where(i => i.Status == InvoiceStatus.Pending && i.DueDate >= today),
                "overdue" => query.Where(i => i.Status == InvoiceStatus.Pending && i.DueDate < today),
                "paid" => query.Where(i => i.Status == InvoiceStatus.Paid),
                "cancelled" => query.Where(i => i.Status == InvoiceStatus.Cancelled),
                _ => query,
            };

            var total = await query.CountAsync();
            var currentPage = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 10, 1, 200);
            var items = await query
                .OrderByDescending(i => i.ReferenceMonth)
                .ThenBy(i => i.DueDate)
                .ThenBy(i => i.Student.FullName)
                .Skip((currentPage - 1) * size)
                .Take(size)
                .ToListAsync();

            return Results.Ok(new
            {
                items = items.Select(i => ToListDto(i, today, now, appOptions.PublicAppUrl)),
                total,
                page = currentPage,
                pageSize = size,
            });
        });

        invoices.MapGet("/summary", async (AppDbContext db, IAppClock clock) =>
        {
            var today = clock.Today;
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var nextMonth = monthStart.AddMonths(1);
            var reference = today.ToString("yyyy-MM");

            var pending = await db.Invoices.Where(i => i.Status == InvoiceStatus.Pending).ToListAsync();
            var overdue = pending.Where(i => i.DueDate < today).ToList();
            var dueCurrent = pending.Where(i => i.DueDate >= today && i.DueDate < nextMonth).ToList();
            var paidThisMonth = await db.Invoices
                .Where(i => i.Status == InvoiceStatus.Paid && i.PaidAt != null && i.PaidAt >= new DateTimeOffset(monthStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero))
                .ToListAsync();

            return Results.Ok(new
            {
                referenceMonth = reference,
                totalOpen = pending.Count,
                overdueCount = overdue.Count,
                overdueAmount = overdue.Sum(i => i.Amount),
                pendingCount = pending.Count - overdue.Count,
                pendingAmount = dueCurrent.Sum(i => i.Amount),
                paidThisMonthCount = paidThisMonth.Count,
                paidThisMonthAmount = paidThisMonth.Sum(i => i.Amount),
            });
        });

        invoices.MapGet("/{id:guid}", async (Guid id, AppDbContext db, IAppClock clock, AppOptions appOptions) =>
        {
            var invoice = await LoadInvoiceAsync(db, id);
            return invoice is null
                ? ApiResults.NotFound("Mensalidade não encontrada.")
                : Results.Ok(ToDetailDto(invoice, clock.Today, clock.UtcNow, appOptions.PublicAppUrl));
        });

        invoices.MapPost("/generate", async (
            GenerateInvoicesRequest request,
            BillingService billing,
            AppDbContext db,
            IAppClock clock,
            AppOptions appOptions) =>
        {
            try
            {
                var result = await billing.GenerateInvoicesAsync(request.ReferenceMonth);
                return Results.Ok(new
                {
                    message = result.Created > 0
                        ? $"{result.Created} mensalidade(s) gerada(s) para {Input.FormatReferenceMonth(result.ReferenceMonth)}."
                        : $"Nenhuma nova mensalidade para {Input.FormatReferenceMonth(result.ReferenceMonth)}. {result.Skipped} já existiam.",
                    result.ReferenceMonth,
                    result.Created,
                    result.Skipped,
                    result.Eligible,
                });
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }
        }).RequireAuthorization("AdminOrReception");

        invoices.MapPost("/{id:guid}/pay", async (
            Guid id,
            PayInvoiceRequest request,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            AppOptions appOptions) =>
        {
            var invoice = await LoadInvoiceAsync(db, id, tracking: true);
            if (invoice is null)
            {
                return ApiResults.NotFound("Mensalidade não encontrada.");
            }

            if (request.PaidDate is not null &&
                (request.PaidDate > clock.Today.AddDays(1) || request.PaidDate < new DateOnly(2000, 1, 1)))
            {
                return ApiResults.BadRequest("Informe uma data de pagamento válida.");
            }

            if (request.Notes is not null && request.Notes.Trim().Length > 500)
            {
                return ApiResults.BadRequest("As observações devem ter no máximo 500 caracteres.");
            }

            try
            {
                await billing.RecordManualPaymentAsync(invoice, request.Method, request.PaidDate, request.Notes);
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }

            var updated = await LoadInvoiceAsync(db, id);
            return Results.Ok(ToDetailDto(updated!, clock.Today, clock.UtcNow, appOptions.PublicAppUrl));
        }).RequireAuthorization("AdminOrReception");

        invoices.MapPost("/{id:guid}/checkout", async (
            Guid id,
            ClaimsPrincipal principal,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            AppOptions appOptions) =>
        {
            var invoice = await db.Invoices.Include(i => i.Student).FirstOrDefaultAsync(i => i.Id == id);
            if (invoice is null)
            {
                return ApiResults.NotFound("Mensalidade não encontrada.");
            }

            try
            {
                var payment = await billing.CreateOrReplaceCheckoutAsync(invoice, invoice.Student, principal.GetUserId());
                return Results.Ok(ToCheckoutDto(payment, appOptions.PublicAppUrl));
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }
        }).RequireAuthorization("AdminOrReception");

        invoices.MapPost("/{id:guid}/cancel", async (
            Guid id,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            AppOptions appOptions) =>
        {
            var invoice = await LoadInvoiceAsync(db, id, tracking: true);
            if (invoice is null)
            {
                return ApiResults.NotFound("Mensalidade não encontrada.");
            }

            try
            {
                await billing.CancelInvoiceAsync(invoice);
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }

            var updated = await LoadInvoiceAsync(db, id);
            return Results.Ok(ToDetailDto(updated!, clock.Today, clock.UtcNow, appOptions.PublicAppUrl));
        }).RequireAuthorization("AdminOnly");

        invoices.MapPost("/{id:guid}/whatsapp-reminder", async (
            Guid id,
            ClaimsPrincipal principal,
            AppDbContext db,
            WhatsAppService whatsApp,
            IAppClock clock) =>
        {
            var invoice = await db.Invoices.Include(i => i.Student).FirstOrDefaultAsync(i => i.Id == id);
            if (invoice is null)
            {
                return ApiResults.NotFound("Mensalidade não encontrada.");
            }

            try
            {
                var message = await whatsApp.QueueManualReminderAsync(invoice, invoice.Student, principal.GetUserId());
                return Results.Ok(new
                {
                    message = "Lembrete colocado na fila de envio. O status será atualizado em instantes.",
                    messageId = message.Id,
                    status = message.Status,
                    createdAt = message.CreatedAt,
                });
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }
        }).RequireAuthorization("AdminOrReception");

        var payments = app.MapGroup("/api/payments").WithTags("Pagamentos").RequireAuthorization();

        payments.MapPost("/{id:guid}/sync", async (
            Guid id,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            AppOptions appOptions) =>
        {
            var invoiceId = await db.Payments.Where(p => p.Id == id).Select(p => (Guid?)p.InvoiceId).FirstOrDefaultAsync();
            if (invoiceId is null)
            {
                return ApiResults.NotFound("Pagamento não encontrado.");
            }

            try
            {
                await billing.SyncPaymentAsync(id);
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }

            var invoice = await LoadInvoiceAsync(db, invoiceId.Value);
            return Results.Ok(ToDetailDto(invoice!, clock.Today, clock.UtcNow, appOptions.PublicAppUrl));
        }).RequireAuthorization("AdminOrReception");

        payments.MapPost("/{id:guid}/refund", async (
            Guid id,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            AppOptions appOptions) =>
        {
            var payment = await db.Payments.Include(p => p.Invoice).FirstOrDefaultAsync(p => p.Id == id);
            if (payment is null)
            {
                return ApiResults.NotFound("Pagamento não encontrado.");
            }

            try
            {
                await billing.RefundPaymentAsync(payment);
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }

            var invoice = await LoadInvoiceAsync(db, payment.InvoiceId);
            return Results.Ok(ToDetailDto(invoice!, clock.Today, clock.UtcNow, appOptions.PublicAppUrl));
        }).RequireAuthorization("AdminOnly");

        app.MapGet("/api/public/pay/{token}", async (string token, AppDbContext db, IAppClock clock) =>
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length is < 16 or > 80)
            {
                return UnavailablePaymentPage();
            }

            var payment = await db.Payments.AsNoTracking()
                .Include(p => p.Invoice)
                .FirstOrDefaultAsync(p => p.PublicToken == token);
            if (payment is null || payment.Status != PaymentStatus.Pending || payment.Invoice.Status != InvoiceStatus.Pending ||
                string.IsNullOrWhiteSpace(payment.CheckoutUrl) ||
                (payment.ExpiresAt is not null && payment.ExpiresAt <= clock.UtcNow))
            {
                return UnavailablePaymentPage();
            }

            return Results.Redirect(payment.CheckoutUrl, permanent: false);
        }).AllowAnonymous().WithTags("Público").RequireRateLimiting("public");

        return app;
    }

    private static Task<Invoice?> LoadInvoiceAsync(AppDbContext db, Guid id, bool tracking = false)
    {
        var query = db.Invoices
            .Include(i => i.Student)
            .Include(i => i.Payments)
            .Include(i => i.WhatsAppMessages)
            .AsSplitQuery();
        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        return query.FirstOrDefaultAsync(i => i.Id == id);
    }

    private static IResult UnavailablePaymentPage() => Results.Content(
        """
        <!doctype html>
        <html lang="pt-BR"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Pagamento indisponível | Forge</title>
        <style>body{font-family:system-ui,sans-serif;background:#14161a;color:#f6f4ef;display:grid;place-items:center;min-height:100vh;margin:0}main{max-width:440px;padding:32px;text-align:center}h1{font-size:24px;margin:0 0 12px}p{color:#b9b3a8;line-height:1.5}</style>
        </head><body><main><h1>Este link de pagamento não está mais disponível.</h1>
        <p>Ele pode ter expirado ou a mensalidade já foi regularizada. Fale com a recepção da Forge para gerar uma nova cobrança.</p></main></body></html>
        """,
        "text/html; charset=utf-8",
        statusCode: StatusCodes.Status404NotFound);

    private static object ToCheckoutDto(Payment p, string publicAppUrl) => new
    {
        paymentId = p.Id,
        checkoutId = p.ProviderCheckoutId,
        provider = p.Provider,
        status = p.Status,
        checkoutUrl = p.CheckoutUrl,
        publicUrl = string.IsNullOrWhiteSpace(p.PublicToken) ? null : $"{publicAppUrl.TrimEnd('/')}/api/public/pay/{p.PublicToken}",
        expiresAt = p.ExpiresAt,
        createdAt = p.CreatedAt,
    };

    private static object ToListDto(Invoice invoice, DateOnly today, DateTimeOffset now, string publicAppUrl)
    {
        var activeCheckout = invoice.Payments
            .Where(p => p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending && !string.IsNullOrWhiteSpace(p.CheckoutUrl))
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefault();
        var confirmed = invoice.Payments
            .Where(p => p.Status == PaymentStatus.Confirmed)
            .OrderByDescending(p => p.PaidAt ?? p.CreatedAt)
            .FirstOrDefault();
        var lastReminder = invoice.WhatsAppMessages.OrderByDescending(m => m.CreatedAt).FirstOrDefault();

        return new
        {
            id = invoice.Id,
            studentId = invoice.StudentId,
            studentName = invoice.Student.FullName,
            studentPhone = invoice.Student.Phone,
            whatsAppOptIn = invoice.Student.WhatsAppOptIn,
            planName = invoice.PlanName,
            referenceMonth = invoice.ReferenceMonth,
            dueDate = invoice.DueDate,
            amount = invoice.Amount,
            status = ComputeStatus(invoice, today),
            daysOverdue = invoice.Status == InvoiceStatus.Pending && invoice.DueDate < today ? today.DayNumber - invoice.DueDate.DayNumber : 0,
            paidAt = invoice.PaidAt,
            paymentMethod = invoice.PaymentMethod,
            createdAt = invoice.CreatedAt,
            activeCheckout = activeCheckout is null ? null : ToCheckoutDto(activeCheckout, publicAppUrl),
            confirmedPayment = confirmed is null ? null : new
            {
                id = confirmed.Id,
                method = confirmed.Method,
                source = confirmed.Source,
                paidAt = confirmed.PaidAt,
                amount = confirmed.Amount,
                providerPaymentId = confirmed.ProviderPaymentId,
            },
            remindersCount = invoice.WhatsAppMessages.Count(m => m.Status != WhatsAppMessageStatus.Cancelled),
            lastReminderAt = lastReminder?.CreatedAt,
            lastReminderStatus = lastReminder?.Status,
        };
    }

    private static object ToDetailDto(Invoice invoice, DateOnly today, DateTimeOffset now, string publicAppUrl)
    {
        var activeCheckout = invoice.Payments
            .Where(p => p.Source == PaymentSource.Online && p.Status == PaymentStatus.Pending && !string.IsNullOrWhiteSpace(p.CheckoutUrl))
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefault();
        var confirmed = invoice.Payments
            .Where(p => p.Status == PaymentStatus.Confirmed)
            .OrderByDescending(p => p.PaidAt ?? p.CreatedAt)
            .FirstOrDefault();
        var lastReminder = invoice.WhatsAppMessages.OrderByDescending(m => m.CreatedAt).FirstOrDefault();
        return new
        {
            id = invoice.Id,
            studentId = invoice.StudentId,
            studentName = invoice.Student.FullName,
            studentPhone = invoice.Student.Phone,
            whatsAppOptIn = invoice.Student.WhatsAppOptIn,
            planName = invoice.PlanName,
            referenceMonth = invoice.ReferenceMonth,
            dueDate = invoice.DueDate,
            amount = invoice.Amount,
            status = ComputeStatus(invoice, today),
            daysOverdue = invoice.Status == InvoiceStatus.Pending && invoice.DueDate < today ? today.DayNumber - invoice.DueDate.DayNumber : 0,
            paidAt = invoice.PaidAt,
            paymentMethod = invoice.PaymentMethod,
            notes = invoice.Notes,
            createdAt = invoice.CreatedAt,
            activeCheckout = activeCheckout is null ? null : ToCheckoutDto(activeCheckout, publicAppUrl),
            confirmedPayment = confirmed is null ? null : new
            {
                id = confirmed.Id,
                method = confirmed.Method,
                source = confirmed.Source,
                paidAt = confirmed.PaidAt,
                amount = confirmed.Amount,
                providerPaymentId = confirmed.ProviderPaymentId,
            },
            remindersCount = invoice.WhatsAppMessages.Count(m => m.Status != WhatsAppMessageStatus.Cancelled),
            lastReminderAt = lastReminder?.CreatedAt,
            lastReminderStatus = lastReminder?.Status,
            payments = invoice.Payments.OrderByDescending(p => p.CreatedAt).Select(p => new
            {
                id = p.Id,
                amount = p.Amount,
                method = p.Method,
                source = p.Source,
                status = p.Status,
                provider = p.Provider,
                providerCheckoutId = p.ProviderCheckoutId,
                providerPaymentId = p.ProviderPaymentId,
                checkoutUrl = p.CheckoutUrl,
                publicUrl = string.IsNullOrWhiteSpace(p.PublicToken) ? null : $"{publicAppUrl.TrimEnd('/')}/api/public/pay/{p.PublicToken}",
                expiresAt = p.ExpiresAt,
                paidAt = p.PaidAt,
                createdAt = p.CreatedAt,
                notes = p.Notes,
            }).ToList(),
            whatsAppMessages = invoice.WhatsAppMessages.OrderByDescending(m => m.CreatedAt).Select(m => new
            {
                id = m.Id,
                phone = m.Phone,
                trigger = m.Trigger,
                status = m.Status,
                providerMessageId = m.ProviderMessageId,
                errorMessage = m.ErrorMessage,
                attemptCount = m.AttemptCount,
                createdAt = m.CreatedAt,
                sentAt = m.SentAt,
                deliveredAt = m.DeliveredAt,
                readAt = m.ReadAt,
                failedAt = m.FailedAt,
            }).ToList(),
        };
    }

    private static string ComputeStatus(Invoice invoice, DateOnly today)
    {
        if (invoice.Status == InvoiceStatus.Pending && invoice.DueDate < today)
        {
            return "Overdue";
        }

        return invoice.Status.ToString();
    }
}
