using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace KTransport.API.Services.Billing
{
    /// <summary>A gateway-side order as returned by Razorpay's Orders API (or synthesized by the mock).</summary>
    public record GatewayOrder(string Id, long AmountPaise, string Currency, string Receipt, string Status);

    /// <summary>
    /// A gateway-side payment attached to an order (Razorpay <c>GET /v1/orders/{id}/payments</c>).
    /// Used by reconciliation to heal a missed <c>payment.captured</c> webhook. Amounts are in paise.
    /// </summary>
    public record GatewayPayment(
        string Id, long AmountPaise, string Currency, string Status,
        string? Method, long? FeePaise, long? TaxPaise, System.DateTime? CapturedAt);

    /// <summary>A gateway-side refund (Razorpay <c>POST /v1/payments/{id}/refund</c>). Amount in paise.</summary>
    public record GatewayRefund(string Id, long AmountPaise, string Currency, string Status);

    /// <summary>
    /// Thin adapter over Razorpay's HTTP API — the only piece that differs between Mock (dev/CI)
    /// and Live. Signature verification is pure crypto and lives in <see cref="RazorpaySignature"/>,
    /// not here, so it is identical and independently testable in both modes.
    /// </summary>
    public interface IRazorpayGateway
    {
        /// <summary>
        /// Create a Razorpay order. <paramref name="amountPaise"/> is in the smallest currency unit
        /// (paise for INR). <paramref name="receipt"/> is our idempotency key for order creation.
        /// </summary>
        Task<GatewayOrder> CreateOrderAsync(
            long amountPaise,
            string currency,
            string receipt,
            IReadOnlyDictionary<string, string>? notes,
            CancellationToken ct = default);

        /// <summary>
        /// Fetch every payment the gateway recorded against an order. Reconciliation (Phase 3) uses
        /// this to detect a captured payment whose webhook never arrived, and heal the grant.
        /// </summary>
        Task<IReadOnlyList<GatewayPayment>> FetchOrderPaymentsAsync(
            string razorpayOrderId,
            CancellationToken ct = default);

        /// <summary>
        /// Create a refund against a captured payment. <paramref name="amountPaise"/> null = full refund,
        /// otherwise a partial refund of that many paise. The refund's lifecycle (processed/failed) still
        /// arrives via <c>refund.*</c> webhooks — this only initiates it.
        /// </summary>
        Task<GatewayRefund> CreateRefundAsync(
            string razorpayPaymentId,
            long? amountPaise,
            IReadOnlyDictionary<string, string>? notes,
            CancellationToken ct = default);
    }
}
