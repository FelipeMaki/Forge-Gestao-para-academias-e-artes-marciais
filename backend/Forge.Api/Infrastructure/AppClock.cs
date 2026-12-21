namespace Forge.Api.Infrastructure;

public interface IAppClock
{
    DateTimeOffset UtcNow { get; }
    DateOnly Today { get; }
    TimeOnly TimeOfDay { get; }
    DateTimeOffset ToLocal(DateTimeOffset value);
}

public sealed class AppClock : IAppClock
{
    private readonly TimeZoneInfo _timeZone;

    public AppClock(IConfiguration configuration)
    {
        var id = configuration["APP_TIMEZONE"] ?? "America/Sao_Paulo";
        try
        {
            _timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            _timeZone = TimeZoneInfo.Utc;
        }
    }

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public DateTimeOffset ToLocal(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, _timeZone);

    public DateOnly Today => DateOnly.FromDateTime(ToLocal(UtcNow).DateTime);

    public TimeOnly TimeOfDay => TimeOnly.FromDateTime(ToLocal(UtcNow).DateTime);
}
