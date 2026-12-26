using System;

namespace KTransport.API.Models.Billing
{
    /// <summary>
    /// Event table, append-only — the idempotency + audit ledger for gateway webhooks.
    /// DELIBERATELY NOT <c>ITenantScopedEntity</c>: the webhook arrives anonymous, so this is a
    /// platform-level table with no query filter — one row per gateway event across all tenants.
    /// <see cref="EventId"/> is UNIQUE per provider (= x-razorpay-event-id), which makes a
    /// redelivered webhook a recognised no-op. <see cref="TenantId"/> is a nullable reference,
    /// resolved from the order. See ADR §2 / §7.
    /// </summary>
    public class WebhookEvent
    {
        public long Id { get; set; }

        public string Provider { get; set; } = "razorpay";

        /// <summary>x-razorpay-event-id. UNIQUE together with <see cref="Provider"/>.</summary>
        public string EventId { get; set; } = string.Empty;

        /// <summary>e.g. payment.captured, payment.failed, refund.processed.</summary>
        public string EventType { get; set; } = string.Empty;

        public bool SignatureVerified { get; set; }

        public WebhookProcessingStatus ProcessingStatus { get; set; } = WebhookProcessingStatus.Received;

        /// <summary>Resolved from the referenced order; null if it could not be resolved.</summary>
        public Guid? TenantId { get; set; }

        public string? RazorpayPaymentId { get; set; }

        public string? RazorpayOrderId { get; set; }

        /// <summary>Raw received request body (exact bytes), for audit and replay.</summary>
        public string PayloadJson { get; set; } = string.Empty;

        public string? Error { get; set; }

        public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

        public DateTime? ProcessedAt { get; set; }
    }
}
