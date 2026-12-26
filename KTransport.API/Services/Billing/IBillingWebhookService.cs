using System.Threading;
using System.Threading.Tasks;

namespace KTransport.API.Services.Billing
{
    public enum WebhookIngestResult
    {
        /// <summary>Signature valid and the event was recorded/applied (return 200).</summary>
        Processed = 0,

        /// <summary>event_id already seen and already finalized — idempotent no-op (return 200).</summary>
        Duplicate = 1,

        /// <summary>Signature verification failed (return 400).</summary>
        SignatureInvalid = 2,

        /// <summary>Transient processing error — ask Razorpay to retry (return 5xx).</summary>
        Error = 3,
    }

    /// <summary>
    /// Ingests a raw Razorpay webhook delivery: verifies the signature on the raw body,
    /// dedupes on x-razorpay-event-id via the <c>webhook_events</c> UNIQUE constraint, and records
    /// the event. The money grant (payments + subscription extension) is wired in Phase 2.
    /// </summary>
    public interface IBillingWebhookService
    {
        Task<WebhookIngestResult> IngestAsync(
            string rawBody,
            string? signatureHeader,
            string? eventIdHeader,
            CancellationToken ct = default);

        /// <summary>
        /// Reconciliation entry point (Phase 3): apply a gateway-confirmed captured payment that the
        /// webhook never delivered, through the SAME exactly-once money core as <see cref="IngestAsync"/>.
        /// Idempotent on <c>billing_payments.razorpay_payment_id</c> — a concurrent or already-processed
        /// webhook makes this a safe no-op. Returns true only when THIS call applied a fresh grant.
        /// </summary>
        Task<bool> ReconcileCapturedAsync(
            long billingOrderId,
            GatewayPayment payment,
            CancellationToken ct = default);
    }
}
