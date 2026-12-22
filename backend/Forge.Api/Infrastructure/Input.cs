using System.Globalization;
using System.Text.RegularExpressions;

namespace Forge.Api.Infrastructure;

public static partial class Input
{
    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string Digits(string? value) =>
        value is null ? string.Empty : NonDigits().Replace(value, string.Empty);

    /// <summary>Normalizes a Brazilian phone number to E.164 (+55DDNNNNNNNNN).</summary>
    public static string? NormalizePhone(string? value)
    {
        var digits = Digits(value);
        if (digits.Length is 10 or 11)
        {
            digits = "55" + digits;
        }

        if (digits.Length is 12 or 13 && digits.StartsWith("55", StringComparison.Ordinal))
        {
            var ddd = int.Parse(digits.AsSpan(2, 2), CultureInfo.InvariantCulture);
            if (ddd >= 11 && ddd <= 99)
            {
                return "+" + digits;
            }
        }

        return null;
    }

    public static bool IsValidEmail(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= 254 && EmailPattern().IsMatch(value.Trim());

    public static bool IsValidReferenceMonth(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        DateTime.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public static DateOnly DueDateFor(string referenceMonth, int dueDay)
    {
        var first = DateOnly.ParseExact(referenceMonth + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var day = Math.Clamp(dueDay, 1, DateTime.DaysInMonth(first.Year, first.Month));
        return new DateOnly(first.Year, first.Month, day);
    }

    public static string FormatReferenceMonth(string referenceMonth)
    {
        if (!IsValidReferenceMonth(referenceMonth))
        {
            return referenceMonth;
        }

        var date = DateOnly.ParseExact(referenceMonth + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return date.ToString("MM/yyyy", CultureInfo.GetCultureInfo("pt-BR"));
    }

    public static string FirstName(string fullName)
    {
        var trimmed = fullName.Trim();
        var index = trimmed.IndexOf(' ');
        return index > 0 ? trimmed[..index] : trimmed;
    }

    public static IEnumerable<int> ParseReminderDays(string? value) =>
        (value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var n) ? n : -1)
            .Where(n => n is >= 1 and <= 365)
            .Distinct()
            .Order();
}
