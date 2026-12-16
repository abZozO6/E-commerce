namespace Ecommerce.Core.Enums;

public enum OrderCancellationResult
{
    /// <summary>The order was cancelled atomically and its stock and pending payments were released.</summary>
    Cancelled,

    /// <summary>No order with the given ID exists for the requesting customer.</summary>
    NotFound,

    /// <summary>The order belongs to the customer but can no longer be cancelled (e.g. already paid or processed).</summary>
    NotCancellable
}
