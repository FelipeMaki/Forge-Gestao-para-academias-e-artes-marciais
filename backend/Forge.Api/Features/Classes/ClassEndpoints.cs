using System.Globalization;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Classes;

public sealed record ClassScheduleInput(int DayOfWeek, string StartTime, string EndTime);
public sealed record ClassRequest(
    string Name,
    Guid ModalityId,
    Guid? InstructorId,
    int Capacity,
    string? Room,
    string? Notes,
    bool IsActive,
    List<ClassScheduleInput>? Schedules);
public sealed record EnrollmentRequest(Guid StudentId);

public static class ClassEndpoints
{
    public static IEndpointRouteBuilder MapClassEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/classes").WithTags("Turmas").RequireAuthorization();

        group.MapGet("", async (AppDbContext db, string? search, Guid? modalityId, string? status) =>
        {
            var query = db.Classes.AsNoTracking()
                .Include(c => c.Modality)
                .Include(c => c.Instructor)
                .Include(c => c.Schedules)
                .Include(c => c.Enrollments)
                .AsSplitQuery();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(c => c.Name.ToLower().Contains(term) || c.Modality.Name.ToLower().Contains(term));
            }

            if (modalityId is not null)
            {
                query = query.Where(c => c.ModalityId == modalityId);
            }

            var normalizedStatus = status?.Trim().ToLowerInvariant();
            if (normalizedStatus == "active")
            {
                query = query.Where(c => c.IsActive);
            }
            else if (normalizedStatus == "inactive")
            {
                query = query.Where(c => !c.IsActive);
            }

            var classes = await query.OrderBy(c => c.Name).ToListAsync();
            return Results.Ok(classes.Select(ToListDto).ToList());
        });

        group.MapGet("/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var classGroup = await LoadClassAsync(db, id, tracking: false);
            if (classGroup is null)
            {
                return ApiResults.NotFound("Turma não encontrada.");
            }

            var activeEnrollments = classGroup.Enrollments
                .Where(e => e.Status == EnrollmentStatus.Active)
                .OrderBy(e => e.Student.FullName)
                .Select(e => new
                {
                    studentId = e.StudentId,
                    fullName = e.Student.FullName,
                    phone = e.Student.Phone,
                    status = e.Student.Status,
                    enrolledAt = e.EnrolledAt,
                    whatsAppOptIn = e.Student.WhatsAppOptIn,
                }).ToList();

            return Results.Ok(new
            {
                id = classGroup.Id,
                name = classGroup.Name,
                modalityId = classGroup.ModalityId,
                modalityName = classGroup.Modality.Name,
                modalityColor = classGroup.Modality.Color,
                modalityType = classGroup.Modality.Type,
                instructorId = classGroup.InstructorId,
                instructorName = classGroup.Instructor?.Name,
                capacity = classGroup.Capacity,
                enrolledCount = activeEnrollments.Count,
                room = classGroup.Room,
                notes = classGroup.Notes,
                isActive = classGroup.IsActive,
                schedules = classGroup.Schedules.OrderBy(s => s.DayOfWeek).ThenBy(s => s.StartTime).Select(ToScheduleDto).ToList(),
                students = activeEnrollments,
            });
        });

        group.MapPost("", async (ClassRequest request, AppDbContext db, AuditService audit) =>
        {
            var error = await ValidateAsync(db, request, existingEnrollments: 0);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            var classGroup = new ClassGroup
            {
                Name = request.Name.Trim(),
                ModalityId = request.ModalityId,
                InstructorId = request.InstructorId,
                Capacity = request.Capacity,
                Room = Input.Clean(request.Room),
                Notes = Input.Clean(request.Notes),
                IsActive = request.IsActive,
            };
            foreach (var schedule in ParseSchedules(request.Schedules!))
            {
                classGroup.Schedules.Add(new ClassSchedule { DayOfWeek = schedule.DayOfWeek, StartTime = schedule.StartTime, EndTime = schedule.EndTime });
            }

            db.Classes.Add(classGroup);
            audit.Add(db, "class.create", "ClassGroup", classGroup.Id, new { name = classGroup.Name });
            await db.SaveChangesAsync();

            var created = await LoadClassAsync(db, classGroup.Id, tracking: false);
            return Results.Created($"/api/classes/{classGroup.Id}", ToListDto(created!));
        }).RequireAuthorization("AdminOrReception");

        group.MapPut("/{id:guid}", async (Guid id, ClassRequest request, AppDbContext db, AuditService audit) =>
        {
            var classGroup = await LoadClassAsync(db, id, tracking: true);
            if (classGroup is null)
            {
                return ApiResults.NotFound("Turma não encontrada.");
            }

            var activeEnrollments = classGroup.Enrollments.Count(e => e.Status == EnrollmentStatus.Active);
            var error = await ValidateAsync(db, request, activeEnrollments);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            classGroup.Name = request.Name.Trim();
            classGroup.ModalityId = request.ModalityId;
            classGroup.InstructorId = request.InstructorId;
            classGroup.Capacity = request.Capacity;
            classGroup.Room = Input.Clean(request.Room);
            classGroup.Notes = Input.Clean(request.Notes);
            classGroup.IsActive = request.IsActive;

            db.ClassSchedules.RemoveRange(classGroup.Schedules);
            classGroup.Schedules.Clear();
            foreach (var schedule in ParseSchedules(request.Schedules!))
            {
                // Add through the DbSet so EF marks the new row as Added even though its Guid key is pre-generated.
                db.ClassSchedules.Add(new ClassSchedule
                {
                    ClassGroupId = classGroup.Id,
                    DayOfWeek = schedule.DayOfWeek,
                    StartTime = schedule.StartTime,
                    EndTime = schedule.EndTime,
                });
            }

            audit.Add(db, "class.update", "ClassGroup", classGroup.Id, new { name = classGroup.Name });
            await db.SaveChangesAsync();
            var updated = await LoadClassAsync(db, classGroup.Id, tracking: false);
            return Results.Ok(ToListDto(updated!));
        }).RequireAuthorization("AdminOrReception");

        group.MapPost("/{id:guid}/enrollments", async (Guid id, EnrollmentRequest request, AppDbContext db, AuditService audit, IAppClock clock) =>
        {
            var classGroup = await LoadClassAsync(db, id, tracking: true);
            if (classGroup is null)
            {
                return ApiResults.NotFound("Turma não encontrada.");
            }

            if (!classGroup.IsActive)
            {
                return ApiResults.BadRequest("Não é possível matricular em uma turma inativa.");
            }

            var student = await db.Students.FirstOrDefaultAsync(s => s.Id == request.StudentId);
            if (student is null)
            {
                return ApiResults.NotFound("Aluno não encontrado.");
            }

            if (student.Status != StudentStatus.Active)
            {
                return ApiResults.BadRequest("Aluno inativo não pode ser matriculado.");
            }

            var activeCount = classGroup.Enrollments.Count(e => e.Status == EnrollmentStatus.Active);
            if (activeCount >= classGroup.Capacity)
            {
                return ApiResults.Conflict("A turma está lotada. Aumente a capacidade ou libere uma vaga.");
            }

            var existing = classGroup.Enrollments.FirstOrDefault(e => e.StudentId == request.StudentId);
            if (existing is { Status: EnrollmentStatus.Active })
            {
                return ApiResults.Conflict("Este aluno já está matriculado na turma.");
            }

            if (existing is not null)
            {
                existing.Status = EnrollmentStatus.Active;
                existing.EnrolledAt = clock.Today;
                existing.CancelledAt = null;
            }
            else
            {
                db.ClassEnrollments.Add(new ClassEnrollment
                {
                    ClassGroupId = id,
                    StudentId = request.StudentId,
                    Status = EnrollmentStatus.Active,
                    EnrolledAt = clock.Today,
                });
            }

            audit.Add(db, "class.enroll", "ClassGroup", id, new { studentId = request.StudentId, studentName = student.FullName });
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Aluno matriculado na turma." });
        }).RequireAuthorization("AdminOrReception");

        group.MapDelete("/{id:guid}/enrollments/{studentId:guid}", async (Guid id, Guid studentId, AppDbContext db, AuditService audit, IAppClock clock) =>
        {
            var enrollment = await db.ClassEnrollments.FirstOrDefaultAsync(e => e.ClassGroupId == id && e.StudentId == studentId);
            if (enrollment is null)
            {
                return ApiResults.NotFound("Matrícula não encontrada.");
            }

            if (enrollment.Status == EnrollmentStatus.Cancelled)
            {
                return Results.NoContent();
            }

            enrollment.Status = EnrollmentStatus.Cancelled;
            enrollment.CancelledAt = clock.UtcNow;
            audit.Add(db, "class.unenroll", "ClassGroup", id, new { studentId });
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization("AdminOrReception");

        return app;
    }

    private static Task<ClassGroup?> LoadClassAsync(AppDbContext db, Guid id, bool tracking)
    {
        var query = db.Classes
            .Include(c => c.Modality)
            .Include(c => c.Instructor)
            .Include(c => c.Schedules)
            .Include(c => c.Enrollments).ThenInclude(e => e.Student)
            .AsSplitQuery();
        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        return query.FirstOrDefaultAsync(c => c.Id == id);
    }

    private static async Task<string?> ValidateAsync(AppDbContext db, ClassRequest request, int existingEnrollments)
    {
        var name = Input.Clean(request.Name);
        if (name is null || name.Length < 3 || name.Length > 120)
        {
            return "Informe um nome de turma entre 3 e 120 caracteres.";
        }

        if (!await db.Modalities.AnyAsync(m => m.Id == request.ModalityId))
        {
            return "Modalidade inválida.";
        }

        if (request.InstructorId is not null && !await db.Instructors.AnyAsync(i => i.Id == request.InstructorId))
        {
            return "Instrutor inválido.";
        }

        if (request.Capacity is < 1 or > 200)
        {
            return "A capacidade deve estar entre 1 e 200 alunos.";
        }

        if (Input.Clean(request.Room) is { Length: > 80 })
        {
            return "A sala deve ter no máximo 80 caracteres.";
        }

        if (Input.Clean(request.Notes) is { Length: > 2000 })
        {
            return "As observações devem ter no máximo 2000 caracteres.";
        }

        if (request.Capacity < existingEnrollments)
        {
            return $"A capacidade não pode ser menor que os {existingEnrollments} alunos já matriculados.";
        }

        if (request.Schedules is null || request.Schedules.Count == 0)
        {
            return "Informe pelo menos um dia e horário para a turma.";
        }

        if (request.Schedules.Count > 14)
        {
            return "Informe no máximo 14 horários por turma.";
        }

        string? parseError = null;
        var parsed = new List<(DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime)>();
        foreach (var schedule in request.Schedules)
        {
            if (schedule.DayOfWeek is < 0 or > 6)
            {
                parseError = "Dia da semana inválido.";
                break;
            }

            if (!TimeOnly.TryParseExact(schedule.StartTime, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !TimeOnly.TryParseExact(schedule.EndTime, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            {
                parseError = "Horário inválido. Use o formato HH:mm.";
                break;
            }

            if (start >= end)
            {
                parseError = "O horário final deve ser depois do horário inicial.";
                break;
            }

            if (parsed.Any(p => p.DayOfWeek == (DayOfWeek)schedule.DayOfWeek && p.StartTime == start))
            {
                parseError = "Há horários duplicados na mesma turma.";
                break;
            }

            parsed.Add(((DayOfWeek)schedule.DayOfWeek, start, end));
        }

        return parseError;
    }

    private static List<(DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime)> ParseSchedules(IEnumerable<ClassScheduleInput> schedules) =>
        schedules.Select(s => (
            (DayOfWeek)s.DayOfWeek,
            TimeOnly.ParseExact(s.StartTime, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture),
            TimeOnly.ParseExact(s.EndTime, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture))).ToList();

    private static object ToScheduleDto(ClassSchedule s) => new
    {
        id = s.Id,
        dayOfWeek = s.DayOfWeek,
        startTime = s.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
        endTime = s.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
    };

    private static object ToListDto(ClassGroup c) => new
    {
        id = c.Id,
        name = c.Name,
        modalityId = c.ModalityId,
        modalityName = c.Modality.Name,
        modalityColor = c.Modality.Color,
        modalityType = c.Modality.Type,
        instructorId = c.InstructorId,
        instructorName = c.Instructor?.Name,
        capacity = c.Capacity,
        enrolledCount = c.Enrollments.Count(e => e.Status == EnrollmentStatus.Active),
        room = c.Room,
        notes = c.Notes,
        isActive = c.IsActive,
        schedules = c.Schedules.OrderBy(s => s.DayOfWeek).ThenBy(s => s.StartTime).Select(ToScheduleDto).ToList(),
        createdAt = c.CreatedAt,
    };
}
