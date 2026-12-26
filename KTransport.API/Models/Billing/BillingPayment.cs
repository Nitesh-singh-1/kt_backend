using System;
using KTransport.API.Common;

namespace KTransport.API.Models.Billing
{
    /// <summary>
    /// Event table, append-only: one row per Razorpay payment event. This is the
    /// authoritative money record. <see cref="RazorpayPaymentId"/> is UNIQUE — it is the
    /// exactly-once key: the subscription grant is applied only inside the transaction that
    /// successfully INSERTs this row, so a retried webhook cannot double-grant. Never UPDATEd
    /// for money; a refund is a separate <see cref="BillingRefund"/> row. See ADR §2.
    /// </summary>
    public class BillingPayment : ITenantScopedEntity
    {
        public long Id { get; set; }

        public Guid TenantId { get; set; }

        public virtual Tenant? Tenant { get; set; }

        public long OrderId { get; set; }

        public virtual BillingOrder? Order { get; set; }

        /// <summary>Razorpay payment id (pay_…). UNIQUE — the exactly-once money key.</summary>
        public string RazorpayPaymentId { get; set; } = string.Empty;

        /// <summary>Denormalized for reconciliation lookups without a join.</summary>
        public string RazorpayOrderId { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public string Currency { get; set; } = "INR";

        public PaymentStatus Status { get; set; }

        /// <summary>upi / card / netbanking / … as reported by Razorpay.</summary>
        public string? Method { get; set; }

        /// <summary>Razorpay's fee for this payment (rupees).</summary>
        public decimal? Fee { get; set; }

        /// <summary>GST Razorpay charged us on its fee (rupees) — recorded for bookkeeping only; not GST-invoiced.</summary>
        public decimal? Tax { get; set; }

        /// <summary>The webhook event id (x-razorpay-event-id) that produced this row.</summary>
        public string? RazorpayEventId { get; set; }

        public DateTime? CapturedAt { get; set; }

        /// <summary>
        /// The access window this payment bought, stamped at grant time.
        ///
        /// It cannot be derived afterwards. The grant extends from whichever is later, the
        /// current expiry or now, so once a later renewal has moved the expiry the original
        /// window is unrecoverable. A receipt has to state the period the customer paid for,
        /// so the fact is recorded on the payment — which is already an append-only row — at
        /// the moment it is true.
        ///
        /// Null for a failed payment, and for captures recorded before this column existed.
        /// </summary>
        public DateTime? PeriodStart { get; set; }

        /// <inheritdoc cref="PeriodStart"/>
        public DateTime? PeriodEnd { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
