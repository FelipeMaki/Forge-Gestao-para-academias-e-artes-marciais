using System.Text.RegularExpressions;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Catalog;

public sealed record ModalityRequest(string Name, ModalityType Type, string Color, int SortOrder, bool IsActive);
public sealed record PlanRequest(string Name, string? Description, decimal MonthlyPrice, bool IsActive);
public sealed record InstructorRequest(string Name, string? Phone, string? Email, bool IsActive);

public static partial class CatalogEndpoints
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var modalities = app.MapGroup("/api/modalities").WithTags("Modalidades").RequireAuthorization();
        modalities.MapGet("", async (AppDbContext db) =>
            Results.Ok(await db.Modalities.AsNoTracking().OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToListAsync()));

        modalities.MapPost("", async (ModalityRequest request, AppDbContext db, AuditService audit) =>
        {
            var error = ValidateModality(request);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            if (await db.Modalities.AnyAsync(m => m.Name.ToLower() == request.Name.Trim().ToLower()))
            {
                return ApiResults.Conflict("Já existe uma modalidade com este nome.");
            }

            var modality = new Modality
            {
                Name = request.Name.Trim(),
                Type = request.Type,
                Color = request.Color,
                SortOrder = request.SortOrder,
                IsActive = request.IsActive,
            };
            db.Modalities.Add(modality);
            audit.Add(db, "modality.create", "Modality", modality.Id, new { name = modality.Name });
            await db.SaveChangesAsync();
            return Results.Created($"/api/modalities/{modality.Id}", modality);
        }).RequireAuthorization("AdminOnly");

        modalities.MapPut("/{id:guid}", async (Guid id, ModalityRequest request, AppDbContext db, AuditService audit) =>
        {
            var modality = await db.Modalities.FindAsync(id);
            if (modality is null)
            {
                return ApiResults.NotFound("Modalidade não encontrada.");
            }

            var error = ValidateModality(request);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            if (await db.Modalities.AnyAsync(m => m.Id != id && m.Name.ToLower() == request.Name.Trim().ToLower()))
            {
                return ApiResults.Conflict("Já existe uma modalidade com este nome.");
            }

            modality.Name = request.Name.Trim();
            modality.Type = request.Type;
            modality.Color = request.Color;
            modality.SortOrder = request.SortOrder;
            modality.IsActive = request.IsActive;
            audit.Add(db, "modality.update", "Modality", modality.Id, new { name = modality.Name, isActive = modality.IsActive });
            await db.SaveChangesAsync();
            return Results.Ok(modality);
        }).RequireAuthorization("AdminOnly");

        modalities.MapDelete("/{id:guid}", async (Guid id, AppDbContext db, AuditService audit) =>
        {
            var modality = await db.Modalities.FindAsync(id);
            if (modality is null)
            {
                return ApiResults.NotFound("Modalidade não encontrada.");
            }

            if (await ModalityInUseAsync(db, id))
            {
                return ApiResults.Conflict(ModalityInUseMessage);
            }

            db.Modalities.Remove(modality);
            audit.Add(db, "modality.delete", "Modality", modality.Id, new { name = modality.Name });
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Corrida entre a verificação e o DELETE: a FK Restrict protege o histórico.
                return ApiResults.Conflict(ModalityInUseMessage);
            }

            return Results.NoContent();
        }).RequireAuthorization("AdminOnly");

        var plans = app.MapGroup("/api/plans").WithTags("Planos").RequireAuthorization();
        plans.MapGet("", async (AppDbContext db) =>
            Results.Ok(await db.Plans.AsNoTracking().OrderBy(p => p.MonthlyPrice).ToListAsync()));

        plans.MapPost("", async (PlanRequest request, AppDbContext db, AuditService audit) =>
        {
            var error = ValidatePlan(request);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            if (await db.Plans.AnyAsync(p => p.Name.ToLower() == request.Name.Trim().ToLower()))
            {
                return ApiResults.Conflict("Já existe um plano com este nome.");
            }

            var plan = new Plan
            {
                Name = request.Name.Trim(),
                Description = Input.Clean(request.Description),
                MonthlyPrice = decimal.Round(request.MonthlyPrice, 2),
                IsActive = request.IsActive,
            };
            db.Plans.Add(plan);
            audit.Add(db, "plan.create", "Plan", plan.Id, new { name = plan.Name, price = plan.MonthlyPrice });
            await db.SaveChangesAsync();
            return Results.Created($"/api/plans/{plan.Id}", plan);
        }).RequireAuthorization("AdminOnly");

        plans.MapPut("/{id:guid}", async (Guid id, PlanRequest request, AppDbContext db, AuditService audit) =>
        {
            var plan = await db.Plans.FindAsync(id);
            if (plan is null)
            {
                return ApiResults.NotFound("Plano não encontrado.");
            }

            var error = ValidatePlan(request);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            if (await db.Plans.AnyAsync(p => p.Id != id && p.Name.ToLower() == request.Name.Trim().ToLower()))
            {
                return ApiResults.Conflict("Já existe um plano com este nome.");
            }

            plan.Name = request.Name.Trim();
            plan.Description = Input.Clean(request.Description);
            plan.MonthlyPrice = decimal.Round(request.MonthlyPrice, 2);
            plan.IsActive = request.IsActive;
            audit.Add(db, "plan.update", "Plan", plan.Id, new { name = plan.Name, price = plan.MonthlyPrice, isActive = plan.IsActive });
            await db.SaveChangesAsync();
            return Results.Ok(plan);
        }).RequireAuthorization("AdminOnly");

        plans.MapDelete("/{id:guid}", async (Guid id, AppDbContext db, AuditService audit) =>
        {
            var plan = await db.Plans.FindAsync(id);
            if (plan is null)
            {
                return ApiResults.NotFound("Plano não encontrado.");
            }

            if (await db.Subscriptions.AnyAsync(s => s.PlanId == id))
            {
                return ApiResults.Conflict("Este plano está vinculado a alunos e mensalidades e não pode ser excluído. Desative-o para impedir novos usos.");
            }

            db.Plans.Remove(plan);
            audit.Add(db, "plan.delete", "Plan", plan.Id, new { name = plan.Name });
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Corrida entre a verificação e o DELETE: a FK Restrict protege o histórico.
                return ApiResults.Conflict("Este plano está vinculado a alunos e mensalidades e não pode ser excluído. Desative-o para impedir novos usos.");
            }

            return Results.NoContent();
        }).RequireAuthorization("AdminOnly");

        var instructors = app.MapGroup("/api/instructors").WithTags("Instrutores").RequireAuthorization();
        instructors.MapGet("", async (AppDbContext db) =>
            Results.Ok(await db.Instructors.AsNoTracking().OrderBy(i => i.Name).ToListAsync()));

        instructors.MapPost("", async (InstructorRequest request, AppDbContext db, AuditService audit) =>
        {
            var error = ValidateInstructor(request);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            var name = Input.Clean(request.Name)!;
            var email = Input.Clean(request.Email);
            var instructor = new Instructor
            {
                Name = name,
                Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Input.NormalizePhone(request.Phone) ?? Input.Clean(request.Phone),
                Email = email,
                IsActive = request.IsActive,
            };
            db.Instructors.Add(instructor);
            audit.Add(db, "instructor.create", "Instructor", instructor.Id, new { name = instructor.Name });
            await db.SaveChangesAsync();
            return Results.Created($"/api/instructors/{instructor.Id}", instructor);
        }).RequireAuthorization("AdminOnly");

        instructors.MapPut("/{id:guid}", async (Guid id, InstructorRequest request, AppDbContext db, AuditService audit) =>
        {
            var instructor = await db.Instructors.FindAsync(id);
            if (instructor is null)
            {
                return ApiResults.NotFound("Instrutor não encontrado.");
            }

            var error = ValidateInstructor(request);
            if (error is not null)
            {
                return ApiResults.BadRequest(error);
            }

            var name = Input.Clean(request.Name)!;
            var email = Input.Clean(request.Email);
            instructor.Name = name;
            instructor.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Input.NormalizePhone(request.Phone) ?? Input.Clean(request.Phone);
            instructor.Email = email;
            instructor.IsActive = request.IsActive;
            audit.Add(db, "instructor.update", "Instructor", instructor.Id);
            await db.SaveChangesAsync();
            return Results.Ok(instructor);
        }).RequireAuthorization("AdminOnly");

        return app;
    }

    private const string ModalityInUseMessage =
        "Esta modalidade está vinculada a alunos ou turmas e não pode ser excluída. Desative-a para impedir novos usos.";

    private static async Task<bool> ModalityInUseAsync(AppDbContext db, Guid id) =>
        await db.Classes.AnyAsync(c => c.ModalityId == id) || await db.StudentModalities.AnyAsync(m => m.ModalityId == id);

    private static string? ValidateModality(ModalityRequest request)
    {
        var name = Input.Clean(request.Name);
        if (name is null || name.Length < 2 || name.Length > 80)
        {
            return "Informe um nome de modalidade entre 2 e 80 caracteres.";
        }

        if (!Enum.IsDefined(request.Type))
        {
            return "Tipo de modalidade inválido.";
        }

        if (request.Color is null || !HexColor().IsMatch(request.Color))
        {
            return "Informe uma cor hexadecimal válida, como #F25A1C.";
        }

        if (request.SortOrder is < 0 or > 999)
        {
            return "A ordem deve estar entre 0 e 999.";
        }

        return null;
    }

    private static string? ValidatePlan(PlanRequest request)
    {
        var name = Input.Clean(request.Name);
        if (name is null || name.Length < 2 || name.Length > 120)
        {
            return "Informe um nome de plano entre 2 e 120 caracteres.";
        }

        if (Input.Clean(request.Description) is { Length: > 500 })
        {
            return "A descrição do plano deve ter no máximo 500 caracteres.";
        }

        if (request.MonthlyPrice <= 0 || request.MonthlyPrice > 50000m)
        {
            return "Informe um valor mensal maior que zero e menor ou igual a 50.000.";
        }

        if (decimal.Round(request.MonthlyPrice, 2) != request.MonthlyPrice)
        {
            return "O valor mensal deve ter no máximo duas casas decimais.";
        }

        return null;
    }

    private static string? ValidateInstructor(InstructorRequest request)
    {
        var name = Input.Clean(request.Name);
        if (name is null || name.Length < 3 || name.Length > 160)
        {
            return "Informe o nome do instrutor.";
        }

        var email = Input.Clean(request.Email);
        if (email is not null && (!Input.IsValidEmail(email) || email.Length > 254))
        {
            return "Informe um e-mail válido ou deixe em branco.";
        }

        if (Input.Clean(request.Phone) is { Length: > 40 })
        {
            return "Informe um telefone válido.";
        }

        return null;
    }
}
