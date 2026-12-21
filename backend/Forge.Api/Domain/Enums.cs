namespace Forge.Api.Domain;

public enum StudentStatus
{
    Active = 1,
    Inactive = 2,
}

public enum ModalityType
{
    Strength = 1,
    MartialArt = 2,
}

public enum EnrollmentStatus
{
    Active = 1,
    Cancelled = 2,
}

public enum SubscriptionStatus
{
    Active = 1,
    Cancelled = 2,
}

public enum InvoiceStatus
{
    Pending = 1,
    Paid = 2,
    Cancelled = 3,
}

public enum PaymentMethod
{
    Pix = 1,
    CreditCard = 2,
    Boleto = 3,
    Cash = 4,
    BankTransfer = 5,
    CardInPerson = 6,
    Other = 7,
    Online = 8,
}

public enum PaymentSource
{
    Online = 1,
    Manual = 2,
}

public enum PaymentStatus
{
    Pending = 1,
    Confirmed = 2,
    Refunded = 3,
    Failed = 4,
    Cancelled = 5,
}

public enum WhatsAppMessageStatus
{
    Queued = 1,
    Sent = 2,
    Delivered = 3,
    Read = 4,
    Failed = 5,
    Cancelled = 6,
}

public enum WhatsAppTrigger
{
    Automatic = 1,
    Manual = 2,
}
