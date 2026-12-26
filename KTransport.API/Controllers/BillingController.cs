using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Authorization;
using KTransport.API.DTOs;
using KTransport.API.Services.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KTransport.API.Controllers
{
    /// <summary>
    /// Tenant-facing subscription billing. Checkout creates a Razorpay order; entitlement is
    /// granted only by the webhook (<see cref="BillingWebhookController"/>), never here.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/billing")]
    public class BillingController : ControllerBase
    {
        private readonly IBillingService _billing;

        public BillingController(IBillingService billing)
        {
            _billing = billing;
        }

        [HttpPost("checkout")]
        [RequirePermission("billing.subscription.manage")]
        public async Task<ActionResult<CheckoutResponse>> Checkout([FromBody] CheckoutRequest request, CancellationToken ct)
        {
            var (ok, error, response) = await _billing.CheckoutAsync(request, GetCurrentUserId(), ct);
            if (!ok) return BadRequest(new { success = false, message = error });
            return Ok(response);
        }

        [HttpPost("verify")]
        [RequirePermission("billing.subscription.manage")]
        public async Task<ActionResult<VerifyResponse>> Verify([FromBody] VerifyRequest request, CancellationToken ct)
        {
            var result = await _billing.VerifyAsync(request, ct);
            if (!result.Acknowledged) return BadRequest(result);
            return Ok(result);
        }

        [HttpGet("subscription")]
        public async Task<ActionResult<SubscriptionStatusDto>> GetSubscription(CancellationToken ct)
            => Ok(await _billing.GetSubscriptionAsync(ct));

        [HttpGet("orders")]
        [RequirePermission("billing.subscription.manage")]
        public async Task<ActionResult<List<BillingOrderDto>>> GetOrders([FromQuery] string? status, CancellationToken ct)
            => Ok(await _billing.GetOrdersAsync(status, ct));

        /// <summary>
        /// Receipt for an order's captured payment. 404 when the order is not this tenant's,
        /// or when no payment was ever captured against it — the same answer either way, so a
        /// caller cannot probe for the existence of another tenant's orders.
        /// </summary>
        [HttpGet("orders/{id:long}/receipt")]
        [RequirePermission("billing.subscription.manage")]
        public async Task<ActionResult<PaymentReceiptDto>> GetReceipt(long id, CancellationToken ct)
        {
            var receipt = await _billing.GetReceiptAsync(id, ct);
            return receipt == null ? NotFound(new { message = "No receipt exists for this order." }) : Ok(receipt);
        }

        [HttpGet("plans")]
        [RequirePermission("billing.subscription.manage")]
        public async Task<ActionResult<List<BillingPlanDto>>> GetPlans(CancellationToken ct)
            => Ok(await _billing.GetPlansAsync(ct));

        /// <summary>
        /// Refund a paid order (full or partial). PLATFORM-ADMIN ONLY: a subscription payment is money a
        /// tenant paid to the platform, so a tenant may never refund it to themselves — only the platform
        /// operator can. Refunding money does not revoke access; that is a separate platform action.
        /// </summary>
        [HttpPost("orders/{id}/refund")]
        [RequirePlatformAdmin]
        public async Task<ActionResult<RefundResponse>> Refund(long id, [FromBody] RefundRequest request, CancellationToken ct)
        {
            var (ok, error, response) = await _billing.RefundAsync(id, request?.Amount, request?.Reason, GetCurrentUserId(), ct);
            if (!ok) return BadRequest(new { success = false, message = error });
            return Ok(response);
        }

        private int? GetCurrentUserId()
        {
            var val = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return int.TryParse(val, out int id) ? id : null;
        }
    }
}
