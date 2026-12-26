using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.DTOs;

namespace KTransport.API.Services.Billing
{
    public interface IBillingService
    {
        /// <summary>
        /// Create (or reuse an open) billing order for the current tenant and return the data the
        /// Razorpay Checkout widget needs. Grants nothing — entitlement follows on the webhook.
        /// </summary>
        Task<(bool ok, string? error, CheckoutResponse? response)> CheckoutAsync(CheckoutRequest request, int? userId, CancellationToken ct = default);

        /// <summary>
        /// Verify the browser client-callback signature (optimistic, non-authoritative). Never grants.
        /// </summary>
        Task<VerifyResponse> VerifyAsync(VerifyRequest request, CancellationToken ct = default);

        Task<SubscriptionStatusDto> GetSubscriptionAsync(CancellationToken ct = default);

        Task<List<BillingOrderDto>> GetOrdersAsync(string? status, CancellationToken ct = default);

        /// <summary>
        /// The receipt for an order's captured payment. Scoped to the caller's tenant, so a
        /// guessed order id from another tenant resolves to nothing rather than to a document
        /// naming someone else's company.
        /// </summary>
        Task<PaymentReceiptDto?> GetReceiptAsync(long orderId, CancellationToken ct = default);

        /// <summary>
        /// Purchasable plans for the current tenant's plan picker — active plans with a payable price,
        /// each flagged <c>isCurrent</c> against the tenant's live subscription. Supplies the plan id the
        /// checkout call needs (the subscription status DTO does not carry one).
        /// </summary>
        Task<List<BillingPlanDto>> GetPlansAsync(CancellationToken ct = default);

        /// <summary>
        /// Plans for the LOGGED-OUT pricing page: the same active, payable plans, but with no tenant
        /// context — so <c>isCurrent</c> is always false and nothing tenant-specific is read. Safe to
        /// serve anonymously; plan names and list prices are public marketing information.
        /// </summary>
        Task<List<BillingPlanDto>> GetPublicPlansAsync(CancellationToken ct = default);

        /// <summary>
        /// Refund a paid order's captured payment (full, or a partial amount in rupees). Validates the
        /// refundable balance, calls the gateway, and records a <c>BillingRefund</c> row idempotently on
        /// the refund id. The refund's Processed/Failed lifecycle still follows on <c>refund.*</c> webhooks;
        /// refunding money does NOT revoke entitlement. Cross-tenant by design (resolves the order by id,
        /// ignoring the tenant filter) — the controller restricts it to the platform operator.
        /// </summary>
        Task<(bool ok, string? error, RefundResponse? response)> RefundAsync(
            long orderId, decimal? amountRupees, string? reason, int? userId, CancellationToken ct = default);
    }
}
