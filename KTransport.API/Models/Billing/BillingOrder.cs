using System;
using KTransport.API.Common;

namespace KTransport.API.Models.Billing
{
    /// <summary>
    /// Aggregate root: one row per checkout intent (a tenant buying/renewing/upgrading a plan).
    /// Created when we ask Razorpay for an order; <see cref="Status"/> is lifecycle only — the
    /// authoritative money record is <see cref="BillingPayment"/>. 14 columns (DB Rule 1).
    /// </summary>
    public class BillingOrder : ITenantScopedEntity
    {
        public long Id { get; set; }

        public Guid TenantId { get; set; }

        public virtual Tenant? Tenant { get; set; }

        /// <summary>Razorpay order id (order_…). Unique — the gateway-side intent key.</summary>
        public string RazorpayOrderId { get; set; } = string.Empty;

        public OrderPurpose Purpose { get; set; }

        /// <summary>Plan being purchased.</summary>
        public Guid TargetPlanId { get; set; }

        public virtual SubscriptionPlan? TargetPlan { get; set; }

        /// <summary>
        /// How many months this order buys (1 / 3 / 6 / 12). Read by the webhook grant, so the
        /// duration a paid order conferred can never be changed by later re-pricing — the same
        /// property <see cref="Amount"/> gives the money.
        /// </summary>
        public int CycleMonths { get; set; } = 1;

        /// <summary>Amount in rupees (precision 14,2). Converted to paise only at the gateway boundary.</summary>
        public decimal Amount { get; set; }

        public string Currency { get; set; } = "INR";

        /// <summary>Internal receipt id — idempotency key for order creation (one open order per receipt).</summary>
        public string Receipt { get; set; } = string.Empty;

        public OrderStatus Status { get; set; } = OrderStatus.Created;

        public string? Notes { get; set; }

        public int? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }
}
