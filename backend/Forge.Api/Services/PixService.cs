using System.Globalization;
using System.Text;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using QRCoder;

namespace Forge.Api.Services;

/// <summary>
/// Builds Pix BR Code (EMV) payloads locally from the gym's Pix key and renders QR Code PNGs.
/// No bank or payment gateway API is involved.
/// </summary>
public sealed class PixService
{
    public static readonly IReadOnlyList<string> KeyTypes = ["cpf", "cnpj", "email", "phone", "random"];

    public static bool IsValidKeyType(string? keyType) =>
        !string.IsNullOrWhiteSpace(keyType) && KeyTypes.Contains(keyType.Trim().ToLowerInvariant());

    public static string? NormalizeKey(string? keyType, string? rawKey)
    {
        var type = keyType?.Trim().ToLowerInvariant();
        var value = rawKey?.Trim();
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        switch (type)
        {
            case "cpf":
            {
                var digits = Input.Digits(value);
                return digits.Length == 11 ? digits : null;
            }
            case "cnpj":
            {
                var digits = Input.Digits(value);
                return digits.Length == 14 ? digits : null;
            }
            case "email":
                return Input.IsValidEmail(value) && value.Length <= 120 ? value.ToLowerInvariant() : null;
            case "phone":
            {
                var normalized = Input.NormalizePhone(value);
                return normalized is null ? null : "+" + normalized.TrimStart('+');
            }
            case "random":
                return value.Length is >= 16 and <= 77 && value.All(c => char.IsLetterOrDigit(c) || c == '-')
                    ? value.ToLowerInvariant()
                    : null;
            default:
                return null;
        }
    }

    public static bool IsConfigured(GymSettings? gym) =>
        gym is not null &&
        IsValidKeyType(gym.PixKeyType) &&
        NormalizeKey(gym.PixKeyType, gym.PixKey) is not null &&
        !string.IsNullOrWhiteSpace(gym.PixHolderName) &&
        !string.IsNullOrWhiteSpace(gym.PixCity);

    public static string TxIdForInvoice(Guid invoiceId) =>
        "FORGE" + invoiceId.ToString("N")[..20].ToUpperInvariant();

    public static string NormalizeEmvText(string? value, int maxLength) => ToAscii(value, maxLength);

    public string BuildPayload(GymSettings gym, decimal? amount, string? txId)
    {
        if (!IsConfigured(gym))
        {
            throw new InvalidOperationException("A chave Pix da academia ainda não está configurada.");
        }

        var key = NormalizeKey(gym.PixKeyType, gym.PixKey)
                  ?? throw new InvalidOperationException("A chave Pix da academia é inválida.");
        var holder = ToAscii(gym.PixHolderName, 25);
        var city = ToAscii(gym.PixCity, 15);
        if (holder.Length == 0 || city.Length == 0)
        {
            throw new InvalidOperationException("Informe o nome do recebedor e a cidade do recebedor para o Pix.");
        }

        var reference = SanitizeTxId(txId);
        var builder = new StringBuilder();
        builder.Append(Field("00", "01"));

        var merchantAccount = Field("00", "br.gov.bcb.pix") + Field("01", key);
        builder.Append(Field("26", merchantAccount));
        builder.Append(Field("52", "0000"));
        builder.Append(Field("53", "986"));
        if (amount is > 0)
        {
            builder.Append(Field("54", amount.Value.ToString("0.00", CultureInfo.InvariantCulture)));
        }

        builder.Append(Field("58", "BR"));
        builder.Append(Field("59", holder));
        builder.Append(Field("60", city));
        builder.Append(Field("62", Field("05", reference)));
        builder.Append("6304");
        builder.Append(Crc16(builder.ToString()));
        return builder.ToString();
    }

    public byte[] GenerateQrPng(string payload, int pixelsPerModule = 8)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data);
        return png.GetGraphic(pixelsPerModule);
    }

    public string ToDataUrl(string payload) =>
        "data:image/png;base64," + Convert.ToBase64String(GenerateQrPng(payload));

    private static string Field(string id, string value)
    {
        if (value.Length > 99)
        {
            throw new InvalidOperationException("Campo Pix excedeu o tamanho máximo permitido.");
        }

        return id + value.Length.ToString("00", CultureInfo.InvariantCulture) + value;
    }

    private static string ToAscii(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character) || character == ' ')
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        var normalized = string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength].TrimEnd();
    }

    private static string SanitizeTxId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "***";
        }

        var cleaned = new string(value.Trim().ToUpperInvariant().Where(c => char.IsLetterOrDigit(c)).ToArray());
        return cleaned.Length == 0 ? "***" : cleaned[..Math.Min(cleaned.Length, 25)];
    }

    private static string Crc16(string value)
    {
        ushort crc = 0xFFFF;
        foreach (var character in value)
        {
            crc ^= (ushort)(character << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0
                    ? (ushort)((crc << 1) ^ 0x1021)
                    : (ushort)(crc << 1);
            }
        }

        return crc.ToString("X4", CultureInfo.InvariantCulture);
    }
}
