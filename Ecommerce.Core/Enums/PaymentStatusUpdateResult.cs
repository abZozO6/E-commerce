namespace Ecommerce.Core.Enums;

public enum PaymentStatusUpdateResult
{
    Updated,
    NotFound,
    NoChange,
    AlreadyPaid,
    InvalidState,
    IncompatiblePaymentMethod
}
