using System;
using System.Collections.Generic;

namespace KTransport.API.DTOs
{
    /// <summary>Checkout request — which plan and why. See contracts/api/razorpay-billing.yaml.</summary>
    public class CheckoutRequest
    {
        public Guid PlanId { get; set; }

        /// <summary>
        /// How many months to buy. Must match an ACTIVE subscription_plan_cycles row for the plan —
        /// the server prices from that row, never from a client-supplied amount or duration.
        /// Defaults to 1 so older clients keep working unchanged.
        /// </summary>
        public int CycleMonths { get; set; } = 1;

        /// <summary>"PlanSubscribe" | "PlanRenew" | "PlanUpgrade".</summary>
        public string Purpose { get; set; } = "PlanSubscribe";

        public string? Notes { get; set; }
    }

    /// <summary>Everything the Razorpay Checkout widget needs. Contains only the PUBLIC key id.</summary>
    public class CheckoutResponse
    {
        public long BillingOrderId { get; set; }
        public string RazorpayOrderId { get; set; } = string.Empty;
        /// <summary>
        /// Public Razorpay key id, or null when this environment has no usable gateway key.
        /// Null is meaningful: the checkout page treats a present key as "pay through Razorpay"
        /// and anything else as "use the dev simulator, or say payment is unavailable".
        /// </summary>
        public string? KeyId { get; set; }
        /// <summary>Amount in paise (Razorpay smallest unit).</summary>
        public long Amount { get; set; }
        public string Currency { get; set; } = "INR";
        public string Receipt { get; set; } = string.Empty;
        public string PlanName { get; set; } = string.Empty;
        /// <summary>Months this order buys — echoed back so the UI can confirm what is being paid for.</summary>
        public int CycleMonths { get; set; } = 1;
    }

    public class VerifyRequest
    {
        public string RazorpayOrderId { get; set; } = string.Empty;
        public string RazorpayPaymentId { get; set; } = string.Empty;
        public string RazorpaySignature { get; set; } = string.Empty;
    }

    public class VerifyResponse
    {
        public bool Acknowledged { get; set; }
        public string OrderStatus { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public class SubscriptionStatusDto
    {
        public string PlanTier { get; set; } = string.Empty;
        public string PlanName { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime? ExpiresAt { get; set; }
        public bool IsAutoRenew { get; set; }
        public decimal MonthlyPrice { get; set; }
        public string Currency { get; set; } = "INR";
        public DateTime? LastPaymentAt { get; set; }
    }

    /// <summary>A purchasable subscription plan for the tenant-facing plan picker (TASK-008).</summary>
    public class BillingPlanDto
    {
        public System.Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Tier { get; set; } = string.Empty;
        public decimal MonthlyPrice { get; set; }
        public string Currency { get; set; } = "INR";
        /// <summary>True when this is the tenant's currently-active plan (drives "Renew" vs "Upgrade/Switch").</summary>
        public bool IsCurrent { get; set; }

        /// <summary>Purchasable durations, cheapest-first by display order. Always contains 1 month.</summary>
        public List<BillingPlanCycleDto> Cycles { get; set; } = new();
    }

    /// <summary>
    /// One purchasable duration of a plan. Savings are DERIVED here, never stored — see ADR
    /// .agent/specs/decisions/multi-month-billing-cycles.md.
    /// </summary>
    public class BillingPlanCycleDto
    {
        public int Months { get; set; }

        /// <summary>Total charged for the whole cycle, in rupees.</summary>
        public decimal Price { get; set; }

        /// <summary>Price ÷ months, for the "₹X/month" line under the option.</summary>
        public decimal PricePerMonth { get; set; }

        /// <summary>(MonthlyPrice × Months) − Price. Zero on the 1-month cycle.</summary>
        public decimal Savings { get; set; }

        /// <summary>Savings as a whole-number percentage, for the "Save 20%" badge.</summary>
        public int SavingsPercent { get; set; }
    }

    /// <summary>Platform-admin refund request for a paid order. See contracts/api/razorpay-billing.yaml.</summary>
    public class RefundRequest
    {
        /// <summary>Partial refund amount in RUPEES. Null/omitted = full refund of the remaining balance.</summary>
        public decimal? Amount { get; set; }

        /// <summary>Free-text reason, stored on the refund and sent to Razorpay as a note.</summary>
        public string? Reason { get; set; }
    }

    public class RefundResponse
    {
        public long OrderId { get; set; }
        public long PaymentId { get; set; }
        public string RazorpayRefundId { get; set; } = string.Empty;
        /// <summary>Refunded amount in rupees.</summary>
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
        /// <summary>"Pending" | "Processed" | "Failed" — initial gateway state; settles via webhook.</summary>
        public string Status { get; set; } = string.Empty;
    }

    /// <summary>
    /// A customer-facing receipt for one captured payment.
    ///
    /// Deliberately a receipt and not a tax invoice: subscription pricing here is
    /// plan-bundled with no GST component, so there is no tax to itemise and calling it an
    /// invoice would misstate what it is. If GST is ever charged on subscriptions this needs
    /// a tax breakdown and a different document title.
    ///
    /// Carries only transactional facts. The seller's own legal identity is static
    /// application config, not per-payment data, so the client renders that block.
    /// </summary>
    public class PaymentReceiptDto
    {
        /// <summary>Stable, human-quotable reference. Derived from the payment, never re-generated.</summary>
        public string ReceiptNo { get; set; } = string.Empty;

        public DateTime IssuedAt { get; set; }

        public string BuyerName { get; set; } = string.Empty;

        public string PlanName { get; set; } = string.Empty;
        public string PlanTier { get; set; } = string.Empty;
        public int CycleMonths { get; set; }

        /// <summary>The access window bought. Null only for captures predating the column.</summary>
        public DateTime? PeriodStart { get; set; }
        public DateTime? PeriodEnd { get; set; }

        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";

        /// <summary>upi, card, netbanking … as the gateway reported it.</summary>
        public string? Method { get; set; }
        public DateTime? PaidAt { get; set; }

        /// <summary>Gateway references, so a disputed payment can be traced on both sides.</summary>
        public string RazorpayPaymentId { get; set; } = string.Empty;
        public string RazorpayOrderId { get; set; } = string.Empty;
        public long OrderId { get; set; }

        /// <summary>True when any refund against this payment has been processed.</summary>
        public bool Refunded { get; set; }
        public decimal RefundedAmount { get; set; }
    }

    public class BillingOrderDto
    {
        public long Id { get; set; }
        public string RazorpayOrderId { get; set; } = string.Empty;
        public string Purpose { get; set; } = string.Empty;
        public string PlanName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? PaidAt { get; set; }
    }
}
