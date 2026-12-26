using System;
using KTransport.API.Common;

namespace KTransport.API.Models.Billing
{
    /// <summary>
    /// Extension (1:1 per tenant): maps a tenant to its Razorpay customer id.
    /// Row existence = "a Razorpay customer exists for this tenant". Not strictly
    /// required for one-time Orders, but kept so Phase-4 Subscriptions/UPI AutoPay
    /// can attach to an existing customer. See ADR razorpay-subscription-billing.
    /// </summary>
    public class BillingCustomer : ITenantScopedEntity
    {
        public long Id { get; set; }

        public Guid TenantId { get; set; }

        public virtual Tenant? Tenant { get; set; }

        /// <summary>Razorpay customer id (cust_…). Unique.</summary>
        public string RazorpayCustomerId { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
