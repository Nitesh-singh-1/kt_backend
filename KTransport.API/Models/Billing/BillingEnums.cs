namespace KTransport.API.Models.Billing
{
    /// <summary>What a <see cref="BillingOrder"/> is paying for. Plan-bundled only — no module purpose (ADR razorpay-subscription-billing).</summary>
    public enum OrderPurpose
    {
        /// <summary>First activation of a paid plan.</summary>
        PlanSubscribe = 0,

        /// <summary>Extending the current plan by another billing cycle.</summary>
        PlanRenew = 1,

        /// <summary>Switching to a higher plan (reseeds modules on grant).</summary>
        PlanUpgrade = 2,
    }

    /// <summary>Lifecycle of a checkout intent. Mutable lifecycle state on a non-money root (the money record is <see cref="BillingPayment"/>).</summary>
    public enum OrderStatus
    {
        Created = 0,
        Paid = 1,
        Failed = 2,
        Expired = 3,
    }

    /// <summary>Immutable snapshot of a Razorpay payment event. A refund is a separate <see cref="BillingRefund"/> row, never a status flip here.</summary>
    public enum PaymentStatus
    {
        Authorized = 0,
        Captured = 1,
        Failed = 2,
    }

    /// <summary>Lifecycle of a refund.</summary>
    public enum RefundStatus
    {
        Pending = 0,
        Processed = 1,
        Failed = 2,
    }

    /// <summary>Processing lifecycle of a received webhook event (the idempotency ledger).</summary>
    public enum WebhookProcessingStatus
    {
        /// <summary>Stored, not yet applied (or mid-retry).</summary>
        Received = 0,

        /// <summary>Business effect applied exactly once.</summary>
        Processed = 1,

        /// <summary>Processing threw; Razorpay will retry (money effect is unique-keyed, so retry is safe).</summary>
        Failed = 2,

        /// <summary>Signature failed, or an event type we intentionally do not act on.</summary>
        Ignored = 3,
    }
}
