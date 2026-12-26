using System;
using KTransport.API.Common;

namespace KTransport.API.Models.Billing
{
    /// <summary>
    /// Event table, append-only: one row per Razorpay refund. A reversal of a
    /// <see cref="BillingPayment"/> is this new row, never a status flip on the payment (DB Rule 4).
    /// </summary>
    public class BillingRefund : ITenantScopedEntity
    {
        public long Id { get; set; }

        public Guid TenantId { get; set; }

        public virtual Tenant? Tenant { get; set; }

        public long PaymentId { get; set; }

        public virtual BillingPayment? Payment { get; set; }

        /// <summary>Razorpay refund id (rfnd_…). Unique.</summary>
        public string RazorpayRefundId { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public string Currency { get; set; } = "INR";

        public RefundStatus Status { get; set; } = RefundStatus.Pending;

        public string? Reason { get; set; }

        /// <summary>The webhook event id that produced/updated this row.</summary>
        public string? RazorpayEventId { get; set; }

        public int? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
