using System.Security.Claims;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Students;

public sealed record StudentModalityInput(Guid ModalityId, string? Graduation);
public sealed record StudentRequest(
    string FullName,
    DateOnly? BirthDate,
    string Phone,
    string? Email,
    string? Address,
    string? GuardianName,
    string? GuardianPhone,
    string? Notes,
    bool WhatsAppOptIn,
    StudentStatus Status,
    Guid? PlanId,
    int? DueDay,
    DateOnly? PlanStartDate,
    List<StudentModalityInput>? Modalities);

public static class StudentEndpoints
{
    public static IEndpointRouteBuilder MapStudentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/students").WithTags("Alunos").RequireAuthorization();

        group.MapGet("", async (
            AppDbContext db,
            string? search,
            string? status,
            Guid? modalityId,
            int? page,
            int? pageSize) =>
        {
            var query = db.Students.AsNoTracking()
                .Include(s => s.Modalities).ThenInclude(m => m.Modality)
                .Include(s => s.Subscriptions).ThenInclude(s => s.Plan)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                var digits = Input.Digits(search);
                query = query.Where(s =>
                    s.FullName.ToLower().Contains(term) ||
                    (s.Email != null && s.Email.ToLower().Contains(term)) ||
                    (digits.Length >= 3 && s.Phone.Contains(digits)));
            }

            var normalizedStatus = status?.Trim().ToLowerInvariant();
            if (normalizedStatus == "active")
            {
                query = query.Where(s => s.Status == StudentStatus.Active);
            }
            else if (normalizedStatus == "inactive")
            {
                query = query.Where(s => s.Status == StudentStatus.Inactive);
            }

            if (modalityId is not null)
            {
                query = query.Where(s => s.Modalities.Any(m => m.ModalityId == modalityId));
            }

            var total = await query.CountAsync();
            var currentPage = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 10, 1, 100);
            var items = await query
                .OrderBy(s => s.FullName)
                .Skip((currentPage - 1) * size)
                .Take(size)
                .ToListAsync();

            return Results.Ok(new
            {
                items = items.Select(ToListDto),
                total,
                page = currentPage,
                pageSize = size,
            });
        });

        group.MapGet("/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var student = await LoadStudentAsync(db, id, tracking: false);
            return student is null ? ApiResults.NotFound("Aluno não encontrado.") : Results.Ok(ToDetailDto(student));
        });

        group.MapPost("", async (StudentRequest request, AppDbContext db, AuditService audit, IAppClock clock) =>
        {
            var defaultDueDay = await db.GymSettings.Select(g => g.DefaultDueDay).FirstOrDefaultAsync();
            var error = Validate(request, clock.Today, out var normalizedPhone, out var normalizedEmail, out var dueDay, defaultDueDay);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            if (normalizedEmail is not null && await db.Students.AnyAsync(s => s.Email != null && s.Email.ToLower() == normalizedEmail))
            {
                return ApiResults.Conflict("Já existe um aluno com este e-mail.");
            }

            var modalities = await ResolveModalitiesAsync(db, request.Modalities);
            if (modalities.Error is not null)
            {
                return ApiResults.BadRequest(modalities.Error);
            }

            Plan? plan = null;
            if (request.PlanId is not null)
            {
                plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId && p.IsActive);
                if (plan is null)
                {
                    return ApiResults.BadRequest("Plano inválido ou inativo.");
                }
            }

            var now = clock.UtcNow;
            var student = new Student
            {
                FullName = request.FullName.Trim(),
                BirthDate = request.BirthDate,
                Phone = normalizedPhone!,
                Email = normalizedEmail,
                Address = Input.Clean(request.Address),
                GuardianName = Input.Clean(request.GuardianName),
                GuardianPhone = string.IsNullOrWhiteSpace(request.GuardianPhone) ? null : Input.NormalizePhone(request.GuardianPhone) ?? Input.Clean(request.GuardianPhone),
                Notes = Input.Clean(request.Notes),
                Status = request.Status,
                WhatsAppOptIn = request.WhatsAppOptIn,
                WhatsAppOptInAt = request.WhatsAppOptIn ? now : null,
                CreatedAt = now,
                UpdatedAt = now,
            };

            foreach (var item in modalities.Items)
            {
                student.Modalities.Add(new StudentModality
                {
                    ModalityId = item.ModalityId,
                    Graduation = item.Graduation,
                    StartedAt = clock.Today,
                });
            }

            if (plan is not null)
            {
                student.Subscriptions.Add(new Subscription
                {
                    PlanId = plan.Id,
                    PlanName = plan.Name,
                    MonthlyPrice = plan.MonthlyPrice,
                    DueDay = dueDay,
                    StartDate = request.PlanStartDate ?? clock.Today,
                    Status = SubscriptionStatus.Active,
                });
            }

            db.Students.Add(student);
            audit.Add(db, "student.create", "Student", student.Id, new { name = student.FullName });
            await db.SaveChangesAsync();

            var created = await LoadStudentAsync(db, student.Id, tracking: false);
            return Results.Created($"/api/students/{student.Id}", ToDetailDto(created!));
        });

        group.MapPut("/{id:guid}", async (Guid id, StudentRequest request, AppDbContext db, AuditService audit, IAppClock clock) =>
        {
            var student = await LoadStudentAsync(db, id, tracking: true);
            if (student is null)
            {
                return ApiResults.NotFound("Aluno não encontrado.");
            }

            var defaultDueDay = await db.GymSettings.Select(g => g.DefaultDueDay).FirstOrDefaultAsync();
            var error = Validate(request, clock.Today, out var normalizedPhone, out var normalizedEmail, out var dueDay, defaultDueDay);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            if (normalizedEmail is not null && await db.Students.AnyAsync(s => s.Id != id && s.Email != null && s.Email.ToLower() == normalizedEmail))
            {
                return ApiResults.Conflict("Já existe um aluno com este e-mail.");
            }

            var modalities = await ResolveModalitiesAsync(db, request.Modalities);
            if (modalities.Error is not null)
            {
                return ApiResults.BadRequest(modalities.Error);
            }

            Plan? plan = null;
            if (request.PlanId is not null)
            {
                plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId);
                if (plan is null)
                {
                    return ApiResults.BadRequest("Plano inválido.");
                }

                if (!plan.IsActive && student.Subscriptions.All(s => s.Status != SubscriptionStatus.Active || s.PlanId != plan.Id))
                {
                    return ApiResults.BadRequest("Plano inativo. Escolha outro plano.");
                }
            }

            var now = clock.UtcNow;
            var wasActive = student.Status == StudentStatus.Active;
            student.FullName = request.FullName.Trim();
            student.BirthDate = request.BirthDate;
            student.Phone = normalizedPhone!;
            student.Email = normalizedEmail;
            student.Address = Input.Clean(request.Address);
            student.GuardianName = Input.Clean(request.GuardianName);
            student.GuardianPhone = string.IsNullOrWhiteSpace(request.GuardianPhone) ? null : Input.NormalizePhone(request.GuardianPhone) ?? Input.Clean(request.GuardianPhone);
            student.Notes = Input.Clean(request.Notes);
            student.Status = request.Status;
            student.UpdatedAt = now;

            if (request.WhatsAppOptIn && !student.WhatsAppOptIn)
            {
                student.WhatsAppOptIn = true;
                student.WhatsAppOptInAt = now;
                student.WhatsAppOptOutAt = null;
            }
            else if (!request.WhatsAppOptIn && student.WhatsAppOptIn)
            {
                student.WhatsAppOptIn = false;
                student.WhatsAppOptOutAt = now;
            }

            // Sync modalities in place (composite key).
            var requestedModalities = modalities.Items.ToDictionary(m => m.ModalityId);
            foreach (var existing in student.Modalities.Where(m => !requestedModalities.ContainsKey(m.ModalityId)).ToList())
            {
                db.StudentModalities.Remove(existing);
                student.Modalities.Remove(existing);
            }

            foreach (var item in modalities.Items)
            {
                var existing = student.Modalities.FirstOrDefault(m => m.ModalityId == item.ModalityId);
                if (existing is null)
                {
                    db.StudentModalities.Add(new StudentModality
                    {
                        StudentId = student.Id,
                        ModalityId = item.ModalityId,
                        Graduation = item.Graduation,
                        StartedAt = clock.Today,
                    });
                }
                else
                {
                    existing.Graduation = item.Graduation;
                }
            }

            var activeSubscription = student.Subscriptions.FirstOrDefault(s => s.Status == SubscriptionStatus.Active);
            if (plan is null)
            {
                if (activeSubscription is not null)
                {
                    activeSubscription.Status = SubscriptionStatus.Cancelled;
                    activeSubscription.EndDate = clock.Today;
                }
            }
            else if (activeSubscription is null)
            {
                db.Subscriptions.Add(new Subscription
                {
                    StudentId = student.Id,
                    PlanId = plan.Id,
                    PlanName = plan.Name,
                    MonthlyPrice = plan.MonthlyPrice,
                    DueDay = dueDay,
                    StartDate = request.PlanStartDate ?? clock.Today,
                    Status = SubscriptionStatus.Active,
                });
            }
            else
            {
                activeSubscription.PlanId = plan.Id;
                activeSubscription.PlanName = plan.Name;
                activeSubscription.MonthlyPrice = plan.MonthlyPrice;
                activeSubscription.DueDay = dueDay;
            }

            if (wasActive && request.Status == StudentStatus.Inactive)
            {
                await DeactivateRelatedAsync(db, student, now);
                audit.Add(db, "student.deactivate", "Student", student.Id);
            }
            else if (!wasActive && request.Status == StudentStatus.Active)
            {
                audit.Add(db, "student.reactivate", "Student", student.Id);
            }
            else
            {
                audit.Add(db, "student.update", "Student", student.Id, new { name = student.FullName });
            }

            await db.SaveChangesAsync();
            var updated = await LoadStudentAsync(db, student.Id, tracking: false);
            return Results.Ok(ToDetailDto(updated!));
        });

        group.MapDelete("/{id:guid}", async (Guid id, AppDbContext db, AuditService audit, IAppClock clock) =>
        {
            var student = await LoadStudentAsync(db, id, tracking: true);
            if (student is null)
            {
                return ApiResults.NotFound("Aluno não encontrado.");
            }

            if (student.Status == StudentStatus.Inactive)
            {
                return Results.NoContent();
            }

            student.Status = StudentStatus.Inactive;
            student.UpdatedAt = clock.UtcNow;
            await DeactivateRelatedAsync(db, student, clock.UtcNow);
            audit.Add(db, "student.deactivate", "Student", student.Id);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        group.MapPost("/{id:guid}/whatsapp-charge", async (
            Guid id,
            ClaimsPrincipal principal,
            AppDbContext db,
            WhatsAppService whatsApp) =>
        {
            var student = await db.Students.FirstOrDefaultAsync(s => s.Id == id);
            if (student is null)
            {
                return ApiResults.NotFound("Aluno não encontrado.");
            }

            var invoice = await db.Invoices
                .Where(i => i.StudentId == id && i.Status == InvoiceStatus.Pending)
                .OrderBy(i => i.DueDate)
                .ThenBy(i => i.CreatedAt)
                .FirstOrDefaultAsync();
            if (invoice is null)
            {
                return ApiResults.BadRequest("Este aluno não possui mensalidades pendentes.");
            }

            try
            {
                var message = await whatsApp.QueueManualReminderAsync(invoice, student, principal.GetUserId());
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
                    invoiceId = invoice.Id,
                    referenceMonth = invoice.ReferenceMonth,
                    dueDate = invoice.DueDate,
                    amount = invoice.Amount,
                    sentAt = message.SentAt,
                    createdAt = message.CreatedAt,
                });
            }
            catch (BillingException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }
        }).RequireAuthorization("AdminOrReception");

        return app;
    }

    private static Task<Student?> LoadStudentAsync(AppDbContext db, Guid id, bool tracking)
    {
        var query = db.Students
            .Include(s => s.Modalities).ThenInclude(m => m.Modality)
            .Include(s => s.Subscriptions).ThenInclude(s => s.Plan)
            .Include(s => s.ClassEnrollments).ThenInclude(e => e.ClassGroup).ThenInclude(c => c.Modality)
            .AsSplitQuery();

        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        return query.FirstOrDefaultAsync(s => s.Id == id);
    }

    private static async Task DeactivateRelatedAsync(AppDbContext db, Student student, DateTimeOffset now)
    {
        foreach (var subscription in student.Subscriptions.Where(s => s.Status == SubscriptionStatus.Active))
        {
            subscription.Status = SubscriptionStatus.Cancelled;
            subscription.EndDate = DateOnly.FromDateTime(now.UtcDateTime);
        }

        foreach (var enrollment in student.ClassEnrollments.Where(e => e.Status == EnrollmentStatus.Active))
        {
            enrollment.Status = EnrollmentStatus.Cancelled;
            enrollment.CancelledAt = now;
        }

        var queued = await db.WhatsAppMessages
            .Where(m => m.StudentId == student.Id && m.Status == WhatsAppMessageStatus.Queued)
            .ToListAsync();
        foreach (var message in queued)
        {
            message.Status = WhatsAppMessageStatus.Cancelled;
            message.CancelledAt = now;
        }
    }

    private static string? Validate(StudentRequest request, DateOnly today, out string? normalizedPhone, out string? normalizedEmail, out int dueDay, int defaultDueDay)
    {
        normalizedPhone = null;
        normalizedEmail = Input.Clean(request.Email)?.ToLowerInvariant();
        dueDay = defaultDueDay;

        var name = Input.Clean(request.FullName);
        if (name is null || name.Length < 3 || name.Length > 160)
        {
            return "Informe o nome completo do aluno.";
        }

        normalizedPhone = Input.NormalizePhone(request.Phone);
        if (normalizedPhone is null)
        {
            return "Informe um telefone brasileiro válido com DDD.";
        }

        if (normalizedEmail is not null && (!Input.IsValidEmail(normalizedEmail) || normalizedEmail.Length > 160))
        {
            return "Informe um e-mail válido ou deixe em branco.";
        }

        if (Input.Clean(request.Address) is { Length: > 240 })
        {
            return "O endereço deve ter no máximo 240 caracteres.";
        }

        if (Input.Clean(request.GuardianName) is { Length: > 160 })
        {
            return "O nome do responsável deve ter no máximo 160 caracteres.";
        }

        if (Input.Clean(request.Notes) is { Length: > 2000 })
        {
            return "As observações devem ter no máximo 2000 caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(request.GuardianPhone) && Input.NormalizePhone(request.GuardianPhone) is null)
        {
            return "Informe um telefone de responsável válido.";
        }

        if (request.BirthDate is not null &&
            (request.BirthDate > today || request.BirthDate < new DateOnly(1900, 1, 1)))
        {
            return "Informe uma data de nascimento válida.";
        }

        if (request.Modalities is not null && request.Modalities.Any(m => Input.Clean(m.Graduation) is { Length: > 80 }))
        {
            return "A graduação deve ter no máximo 80 caracteres.";
        }

        if (request.PlanStartDate is not null && request.PlanStartDate < new DateOnly(2000, 1, 1))
        {
            return "Informe uma data de início de plano válida.";
        }

        if (request.PlanStartDate is not null && request.PlanStartDate > today.AddYears(1))
        {
            return "A data de início do plano não pode estar tão distante no futuro.";
        }

        if (!Enum.IsDefined(request.Status))
        {
            return "Status do aluno inválido.";
        }

        dueDay = request.DueDay ?? (defaultDueDay is >= 1 and <= 31 ? defaultDueDay : 10);
        if (dueDay is < 1 or > 31)
        {
            return "O dia de vencimento deve estar entre 1 e 31.";
        }

        return null;
    }

    private static async Task<(List<StudentModalityInput> Items, string? Error)> ResolveModalitiesAsync(
        AppDbContext db, List<StudentModalityInput>? inputs)
    {
        var items = (inputs ?? []).GroupBy(i => i.ModalityId).Select(g => g.First()).ToList();
        if (items.Count == 0)
        {
            return (items, null);
        }

        var ids = items.Select(i => i.ModalityId).ToList();
        var found = await db.Modalities.Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToListAsync();
        if (found.Count != ids.Count)
        {
            return (items, "Uma ou mais modalidades informadas não existem.");
        }

        var cleaned = items.Select(i => new StudentModalityInput(
            i.ModalityId,
            string.IsNullOrWhiteSpace(i.Graduation) ? null : i.Graduation.Trim())).ToList();
        if (cleaned.Any(i => i.Graduation is { Length: > 80 }))
        {
            return (cleaned, "A graduação deve ter no máximo 80 caracteres.");
        }

        return (cleaned, null);
    }

    private static object ToListDto(Student s)
    {
        var subscription = s.Subscriptions.FirstOrDefault(sub => sub.Status == SubscriptionStatus.Active);
        return new
        {
            id = s.Id,
            fullName = s.FullName,
            phone = s.Phone,
            email = s.Email,
            status = s.Status,
            whatsAppOptIn = s.WhatsAppOptIn,
            modalities = s.Modalities
                .OrderBy(m => m.Modality.SortOrder)
                .Select(m => new { modalityId = m.ModalityId, name = m.Modality.Name, type = m.Modality.Type, color = m.Modality.Color, graduation = m.Graduation })
                .ToList(),
            plan = subscription is null ? null : new { planId = subscription.PlanId, planName = subscription.PlanName, monthlyPrice = subscription.MonthlyPrice, dueDay = subscription.DueDay },
            createdAt = s.CreatedAt,
        };
    }

    private static object ToDetailDto(Student s)
    {
        var subscription = s.Subscriptions.FirstOrDefault(sub => sub.Status == SubscriptionStatus.Active);
        return new
        {
            id = s.Id,
            fullName = s.FullName,
            birthDate = s.BirthDate,
            phone = s.Phone,
            email = s.Email,
            address = s.Address,
            guardianName = s.GuardianName,
            guardianPhone = s.GuardianPhone,
            notes = s.Notes,
            status = s.Status,
            whatsAppOptIn = s.WhatsAppOptIn,
            whatsAppOptInAt = s.WhatsAppOptInAt,
            whatsAppOptOutAt = s.WhatsAppOptOutAt,
            createdAt = s.CreatedAt,
            updatedAt = s.UpdatedAt,
            modalities = s.Modalities
                .OrderBy(m => m.Modality.SortOrder)
                .Select(m => new
                {
                    modalityId = m.ModalityId,
                    name = m.Modality.Name,
                    type = m.Modality.Type,
                    color = m.Modality.Color,
                    graduation = m.Graduation,
                    startedAt = m.StartedAt,
                    promotedAt = m.PromotedAt,
                }).ToList(),
            subscription = subscription is null ? null : new
            {
                id = subscription.Id,
                planId = subscription.PlanId,
                planName = subscription.PlanName,
                monthlyPrice = subscription.MonthlyPrice,
                dueDay = subscription.DueDay,
                startDate = subscription.StartDate,
                status = subscription.Status,
            },
            classes = s.ClassEnrollments
                .Where(e => e.Status == EnrollmentStatus.Active)
                .Select(e => new
                {
                    classGroupId = e.ClassGroupId,
                    className = e.ClassGroup.Name,
                    modalityName = e.ClassGroup.Modality.Name,
                    color = e.ClassGroup.Modality.Color,
                    enrolledAt = e.EnrolledAt,
                }).OrderBy(c => c.className).ToList(),
        };
    }
}
