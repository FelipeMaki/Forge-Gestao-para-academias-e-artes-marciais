using System.Security.Claims;

namespace Forge.Api.Infrastructure;

public static class ApiResults
{
    public static IResult BadRequest(string message, IDictionary<string, string[]>? errors = null) =>
        Results.BadRequest(new { message, errors });

    public static IResult NotFound(string message = "Recurso não encontrado.") =>
        Results.NotFound(new { message });

    public static IResult Conflict(string message) =>
        Results.Conflict(new { message });

    public static IResult Unauthorized(string message = "Não autenticado.") =>
        Results.Json(new { message }, statusCode: StatusCodes.Status401Unauthorized);

    public static IResult Forbidden(string message = "Você não tem permissão para esta ação.") =>
        Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);

    public static IResult Unprocessable(string message) =>
        Results.Json(new { message }, statusCode: StatusCodes.Status422UnprocessableEntity);

    public static IResult ServiceUnavailable(string message) =>
        Results.Json(new { message }, statusCode: StatusCodes.Status503ServiceUnavailable);

    public static IResult PayloadTooLarge(string message = "Requisição muito grande.") =>
        Results.Json(new { message }, statusCode: StatusCodes.Status413PayloadTooLarge);
}

public static class ClaimsPrincipalExtensions
{
    public static Guid? GetUserId(this ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var id) ? id : null;
    }

    public static string? GetDisplayName(this ClaimsPrincipal? principal) =>
        principal?.FindFirstValue("fullName") ?? principal?.Identity?.Name;
}
