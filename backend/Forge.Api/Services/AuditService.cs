using System.Text.Json;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;

namespace Forge.Api.Services;

public sealed class AuditService(IHttpContextAccessor httpContextAccessor)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public void Add(AppDbContext db, string action, string entityType, object entityId, object? details = null)
    {
        var context = httpContextAccessor.HttpContext;
        db.AuditLogs.Add(new AuditLog
        {
            UserId = context?.User.GetUserId(),
            UserName = context?.User.GetDisplayName(),
            Action = action,
            EntityType = entityType,
            EntityId = Convert.ToString(entityId, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            Details = JsonSerializer.Serialize(details ?? new { }, JsonOptions),
            IpAddress = context?.Connection.RemoteIpAddress?.ToString(),
            Timestamp = DateTimeOffset.UtcNow,
        });
    }

    public void AddSystem(AppDbContext db, string action, string entityType, object entityId, object? details = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserName = "system",
            Action = action,
            EntityType = entityType,
            EntityId = Convert.ToString(entityId, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            Details = JsonSerializer.Serialize(details ?? new { }, JsonOptions),
            Timestamp = DateTimeOffset.UtcNow,
        });
    }
}
