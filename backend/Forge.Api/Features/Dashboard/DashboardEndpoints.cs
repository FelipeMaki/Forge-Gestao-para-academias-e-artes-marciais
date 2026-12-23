using System.Globalization;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Dashboard;

public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/dashboard", async (AppDbContext db, IAppClock clock, WhatsAppOptions whatsAppOptions) =>
        {
            var today = clock.Today;
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var nextMonth = monthStart.AddMonths(1);
            var firstMonth = monthStart.AddMonths(-5);
            var firstMonthUtc = new DateTimeOffset(firstMonth.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var nextMonthUtc = new DateTimeOffset(nextMonth.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

            var activeStudents = await db.Students.CountAsync(s => s.Status == StudentStatus.Active);
            var activeClasses = await db.Classes.CountAsync(c => c.IsActive);

            var pendingInvoices = await db.Invoices.AsNoTracking()
                .Include(i => i.Student)
                .Where(i => i.Status == InvoiceStatus.Pending && i.DueDate < today)
                .OrderBy(i => i.DueDate)
                .ToListAsync();

            var confirmedPayments = await db.Payments.AsNoTracking()
                .Include(p => p.Invoice).ThenInclude(i => i.Student)
                .Where(p => p.Status == PaymentStatus.Confirmed && p.PaidAt != null && p.PaidAt >= firstMonthUtc && p.PaidAt < nextMonthUtc)
                .OrderByDescending(p => p.PaidAt)
                .ToListAsync();

            var revenueByMonth = new Dictionary<string, decimal>();
            for (var i = 0; i < 6; i++)
            {
                revenueByMonth[firstMonth.AddMonths(i).ToString("yyyy-MM", CultureInfo.InvariantCulture)] = 0m;
            }

            foreach (var payment in confirmedPayments)
            {
                var local = clock.ToLocal(payment.PaidAt!.Value);
                var key = local.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                if (revenueByMonth.ContainsKey(key))
                {
                    revenueByMonth[key] += payment.Amount;
                }
            }

            var monthlyRevenue = revenueByMonth.Select(kv => new { month = kv.Key, received = kv.Value }).ToList();
            var currentKey = monthStart.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var receivedThisMonth = revenueByMonth[currentKey];

            var recentPayments = confirmedPayments
                .OrderByDescending(p => p.PaidAt)
                .Take(6)
                .Select(p => new
                {
                    id = p.Id,
                    studentName = p.Invoice.Student.FullName,
                    amount = p.Amount,
                    method = p.Method,
                    paidAt = p.PaidAt,
                }).ToList();

            var todayDay = today.DayOfWeek;
            var classes = await db.Classes.AsNoTracking()
                .Include(c => c.Modality)
                .Include(c => c.Instructor)
                .Include(c => c.Schedules)
                .Include(c => c.Enrollments)
                .AsSplitQuery()
                .Where(c => c.IsActive && c.Schedules.Any(s => s.DayOfWeek == todayDay))
                .ToListAsync();

            var todaysClasses = classes
                .SelectMany(c => c.Schedules.Where(s => s.DayOfWeek == todayDay).Select(s => new
                {
                    classId = c.Id,
                    name = c.Name,
                    modalityName = c.Modality.Name,
                    color = c.Modality.Color,
                    instructorName = c.Instructor?.Name,
                    room = c.Room,
                    startTime = s.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                    endTime = s.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                    enrolledCount = c.Enrollments.Count(e => e.Status == EnrollmentStatus.Active),
                    capacity = c.Capacity,
                }))
                .OrderBy(c => c.startTime)
                .ToList();

            var monthStartUtc = new DateTimeOffset(monthStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var whatsAppMessages = await db.WhatsAppMessages.AsNoTracking()
                .Where(m => m.Trigger == WhatsAppTrigger.Automatic && m.CreatedAt >= monthStartUtc)
                .Select(m => new { m.Status })
                .ToListAsync();
            var remindersQueuedOrSent = whatsAppMessages.Count(m => m.Status is WhatsAppMessageStatus.Queued or WhatsAppMessageStatus.Sent or WhatsAppMessageStatus.Delivered or WhatsAppMessageStatus.Read);
            var remindersDelivered = whatsAppMessages.Count(m => m.Status is WhatsAppMessageStatus.Delivered or WhatsAppMessageStatus.Read);
            var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync();

            return Results.Ok(new
            {
                today,
                activeStudents,
                activeClasses,
                receivedThisMonth,
                overdueCount = pendingInvoices.Count,
                overdueAmount = pendingInvoices.Sum(i => i.Amount),
                monthlyRevenue,
                todaysClasses,
                recentPayments,
                overdueInvoices = pendingInvoices.Take(6).Select(i => new
                {
                    id = i.Id,
                    studentId = i.StudentId,
                    studentName = i.Student.FullName,
                    studentPhone = i.Student.Phone,
                    referenceMonth = i.ReferenceMonth,
                    dueDate = i.DueDate,
                    amount = i.Amount,
                    daysOverdue = today.DayNumber - i.DueDate.DayNumber,
                    whatsAppOptIn = i.Student.WhatsAppOptIn,
                }).ToList(),
                whatsApp = new
                {
                    remindersThisMonth = remindersQueuedOrSent,
                    deliveredThisMonth = remindersDelivered,
                    configured = whatsAppOptions.IsConfigured && PixService.IsConfigured(gym),
                },
            });
        }).RequireAuthorization();

        return app;
    }
}
