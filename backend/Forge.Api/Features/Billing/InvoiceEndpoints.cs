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
                items = items.Select(i => ToListDto(i, today)),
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

        invoices.MapGet("/{id:guid}", async (Guid id, AppDbContext db, IAppClock clock, PixService pixService) =>
        {
            var invoice = await LoadInvoiceAsync(db, id);
            return invoice is null
                ? ApiResults.NotFound("Mensalidade não encontrada.")
                : Results.Ok(await ToDetailDtoAsync(db, invoice, clock.Today, pixService));
        });

        invoices.MapPost("/generate", async (
            GenerateInvoicesRequest request,
            BillingService billing) =>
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
            ClaimsPrincipal principal,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            PixService pixService) =>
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
                await billing.RecordManualPaymentAsync(invoice, request.Method, request.PaidDate, request.Notes, principal.GetUserId());
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }

            var updated = await LoadInvoiceAsync(db, id);
            return Results.Ok(await ToDetailDtoAsync(db, updated!, clock.Today, pixService));
        }).RequireAuthorization("AdminOrReception");

        invoices.MapPost("/{id:guid}/cancel", async (
            Guid id,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            PixService pixService) =>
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
            return Results.Ok(await ToDetailDtoAsync(db, updated!, clock.Today, pixService));
        }).RequireAuthorization("AdminOnly");

        invoices.MapPost("/{id:guid}/whatsapp-reminder", async (
            Guid id,
            ClaimsPrincipal principal,
            AppDbContext db,
            WhatsAppService whatsApp,
            IAppClock clock,
            PixService pixService) =>
        {
            var invoice = await db.Invoices.Include(i => i.Student).FirstOrDefaultAsync(i => i.Id == id);
            if (invoice is null)
            {
                return ApiResults.NotFound("Mensalidade não encontrada.");
            }

            try
            {
                var message = await whatsApp.QueueManualReminderAsync(invoice, invoice.Student, principal.GetUserId());
                message = await whatsApp.SendQueuedMessageAsync(message.Id);
                var text = message.Status switch
                {
                    WhatsAppMessageStatus.Sent or WhatsAppMessageStatus.Delivered or WhatsAppMessageStatus.Read =>
                        "Cobrança enviada pelo WhatsApp.",
                    WhatsAppMessageStatus.Failed =>
                        "Não foi possível enviar a cobrança pelo WhatsApp: " + (message.ErrorMessage ?? "falha na integração."),
                    _ => "A cobrança não pôde ser enviada agora e ficou na fila para nova tentativa.",
                };
                return Results.Ok(new
                {
                    message = text,
                    messageId = message.Id,
                    status = message.Status,
                    errorMessage = message.ErrorMessage,
                    sentAt = message.SentAt,
                    createdAt = message.CreatedAt,
                });
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }
        }).RequireAuthorization("AdminOrReception");

        var payments = app.MapGroup("/api/payments").WithTags("Pagamentos").RequireAuthorization();

        payments.MapPost("/{id:guid}/undo", async (
            Guid id,
            AppDbContext db,
            BillingService billing,
            IAppClock clock,
            PixService pixService) =>
        {
            var payment = await db.Payments.Include(p => p.Invoice).FirstOrDefaultAsync(p => p.Id == id);
            if (payment is null)
            {
                return ApiResults.NotFound("Pagamento não encontrado.");
            }

            try
            {
                await billing.UndoPaymentAsync(payment);
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }

            var invoice = await LoadInvoiceAsync(db, payment.InvoiceId);
            return Results.Ok(await ToDetailDtoAsync(db, invoice!, clock.Today, pixService));
        }).RequireAuthorization("AdminOnly");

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

    private static object ToListDto(Invoice invoice, DateOnly today)
    {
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
            confirmedPayment = confirmed is null ? null : new
            {
                id = confirmed.Id,
                method = confirmed.Method,
                paidAt = confirmed.PaidAt,
                amount = confirmed.Amount,
            },
            remindersCount = invoice.WhatsAppMessages.Count(m => m.Status != WhatsAppMessageStatus.Cancelled),
            lastReminderAt = lastReminder?.CreatedAt,
            lastReminderStatus = lastReminder?.Status,
        };
    }

    private static async Task<object> ToDetailDtoAsync(
        AppDbContext db,
        Invoice invoice,
        DateOnly today,
        PixService pixService)
    {
        var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync();
        var pixConfigured = PixService.IsConfigured(gym);
        object? pix = null;
        if (invoice.Status == InvoiceStatus.Pending && pixConfigured && gym is not null)
        {
            try
            {
                var payload = pixService.BuildPayload(gym, invoice.Amount, PixService.TxIdForInvoice(invoice.Id));
                pix = new
                {
                    payload,
                    qrCodeDataUrl = pixService.ToDataUrl(payload),
                };
            }
            catch (InvalidOperationException)
            {
                pix = null;
            }
        }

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
            pixConfigured,
            pix,
            confirmedPayment = confirmed is null ? null : new
            {
                id = confirmed.Id,
                method = confirmed.Method,
                paidAt = confirmed.PaidAt,
                amount = confirmed.Amount,
            },
            remindersCount = invoice.WhatsAppMessages.Count(m => m.Status != WhatsAppMessageStatus.Cancelled),
            lastReminderAt = lastReminder?.CreatedAt,
            lastReminderStatus = lastReminder?.Status,
            payments = invoice.Payments.OrderByDescending(p => p.CreatedAt).Select(p => new
            {
                id = p.Id,
                amount = p.Amount,
                method = p.Method,
                status = p.Status,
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
