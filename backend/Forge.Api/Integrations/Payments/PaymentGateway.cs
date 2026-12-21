namespace Forge.Api.Integrations.Payments;

public sealed record CheckoutRequest(
    Guid InvoiceId,
    decimal Amount,
    DateOnly DueDate,
    string Description,
    string? StudentName,
    string? StudentEmail,
    string? StudentPhone,
    string? ReferenceMonth);

public sealed record CheckoutResult(
    string Provider,
    string CheckoutId,
    string CheckoutUrl,
    DateTimeOffset ExpiresAt,
    string? RawJson);

public enum GatewayCheckoutStatus
{
    Pending,
    Paid,
    Cancelled,
    Expired,
    Unknown,
}

public sealed record CheckoutStatusResult(
    GatewayCheckoutStatus Status,
    string? PaymentId,
    decimal? PaidAmount,
    DateTimeOffset? PaidAt,
    string? RawJson);

public interface IPaymentGateway
{
    string Provider { get; }
    bool IsConfigured { get; }
    Task<CheckoutResult> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct);
    Task<CheckoutStatusResult> GetCheckoutStatusAsync(string checkoutId, CancellationToken ct);
    Task CancelCheckoutAsync(string checkoutId, CancellationToken ct);
    Task RefundPaymentAsync(string paymentId, CancellationToken ct);
}

public sealed class PaymentGatewayException(string message, Exception? inner = null) : Exception(message, inner);
