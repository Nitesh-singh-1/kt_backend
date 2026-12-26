using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace KTransport.API.Services.Billing
{
    /// <summary>
    /// Dev/CI gateway — synthesizes Razorpay-shaped ids with no network call, so the whole
    /// checkout → webhook → grant flow runs locally without live keys (mirrors the EWayBill
    /// Mock adapter and the local MinIO provider switch). A matching mock webhook can be signed
    /// with the configured WebhookSecret via <see cref="RazorpaySignature.ComputeHex"/>.
    /// </summary>
    public class MockRazorpayGateway : IRazorpayGateway
    {
        public Task<GatewayOrder> CreateOrderAsync(
            long amountPaise,
            string currency,
            string receipt,
            IReadOnlyDictionary<string, string>? notes,
            CancellationToken ct = default)
        {
            var id = "order_MOCK" + Guid.NewGuid().ToString("N").Substring(0, 14);
            return Task.FromResult(new GatewayOrder(id, amountPaise, currency, receipt, "created"));
        }

        /// <summary>
        /// Dev mock reports no gateway-side payments: the dev heal path is driven by replaying a
        /// signed mock webhook, not by polling. Reconciliation therefore never auto-heals in Mock,
        /// which keeps the mock deterministic and side-effect free.
        /// </summary>
        public Task<IReadOnlyList<GatewayPayment>> FetchOrderPaymentsAsync(
            string razorpayOrderId,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<GatewayPayment>>(Array.Empty<GatewayPayment>());

        public Task<GatewayRefund> CreateRefundAsync(
            string razorpayPaymentId,
            long? amountPaise,
            IReadOnlyDictionary<string, string>? notes,
            CancellationToken ct = default)
        {
            var id = "rfnd_MOCK" + Guid.NewGuid().ToString("N").Substring(0, 14);
            // Mock refunds settle immediately; Live refunds start "pending" and settle via webhook.
            return Task.FromResult(new GatewayRefund(id, amountPaise ?? 0, "INR", "processed"));
        }
    }
}
