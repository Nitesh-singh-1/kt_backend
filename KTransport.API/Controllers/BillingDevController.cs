using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Authorization;
using KTransport.API.Configuration;
using KTransport.API.Data;
using KTransport.API.Models.Billing;
using KTransport.API.Services.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KTransport.API.Controllers
{
    /// <summary>
    /// DEV-ONLY payment simulator. Lets the whole checkout → webhook → grant flow be driven from the
    /// UI with no Razorpay account: it synthesizes a Razorpay-shaped event, signs it with the
    /// configured WebhookSecret, and feeds it through the REAL
    /// <see cref="IBillingWebhookService.IngestAsync"/> path — so signature verification, the
    /// two-layer idempotency guard and the entitlement grant are all genuinely exercised.
    ///
    /// SAFETY — this endpoint mints entitlement without money, so it is gated THREE ways and every
    /// gate must pass: ASPNETCORE_ENVIRONMENT must be Development, the Razorpay adapter must be Mock
    /// (never Live), and the caller must hold billing.subscription.manage in their own tenant. Any
    /// gate failing returns 404 so the route is not even discoverable off a dev box.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/billing/dev")]
    public class BillingDevController : ControllerBase
    {
        private readonly KTransportDbContext _db;
        private readonly IBillingWebhookService _webhook;
        private readonly RazorpayOptions _options;
        private readonly IWebHostEnvironment _env;

        public BillingDevController(
            KTransportDbContext db,
            IBillingWebhookService webhook,
            IOptions<RazorpayOptions> options,
            IWebHostEnvironment env)
        {
            _db = db;
            _webhook = webhook;
            _options = options.Value;
            _env = env;
        }

        /// <summary>Both hard gates: dev environment AND a non-Live adapter.</summary>
        private bool SimulationAllowed => _env.IsDevelopment() && !_options.IsLive;

        /// <summary>
        /// Tells the UI whether the simulator can be offered, and why online payment is unavailable.
        /// 404 (not 403) outside development so production never advertises the route.
        /// </summary>
        [HttpGet("status")]
        [RequirePermission("billing.subscription.manage")]
        public ActionResult<object> Status()
        {
            if (!SimulationAllowed) return NotFound();

            return Ok(new
            {
                enabled = true,
                adapter = _options.Adapter,
                hasKeyId = !string.IsNullOrWhiteSpace(_options.KeyId),
                hasWebhookSecret = !string.IsNullOrWhiteSpace(_options.WebhookSecret),
            });
        }

        /// <summary>
        /// Simulate the gateway callback for an order the caller's own tenant owns. The order lookup
        /// runs under the normal tenant query filter, so one tenant can never simulate another's order.
        /// </summary>
        [HttpPost("simulate-payment")]
        [RequirePermission("billing.subscription.manage")]
        public async Task<ActionResult<object>> SimulatePayment(
            [FromBody] SimulatePaymentRequest request,
            CancellationToken ct)
        {
            if (!SimulationAllowed) return NotFound();

            if (string.IsNullOrWhiteSpace(_options.WebhookSecret))
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Razorpay:WebhookSecret is not set, so a simulated webhook cannot be signed. "
                            + "appsettings.Development.json ships with a dev value — restore it there "
                            + "(or override it with dotnet user-secrets) and restart the API.",
                });
            }

            var outcome = (request.Outcome ?? "captured").Trim().ToLowerInvariant();
            if (outcome != "captured" && outcome != "failed")
                return BadRequest(new { success = false, message = "Outcome must be 'captured' or 'failed'." });

            // Tenant-scoped on purpose (no IgnoreQueryFilters) — a dev user may only simulate their own orders.
            var order = await _db.BillingOrders.FirstOrDefaultAsync(o => o.Id == request.BillingOrderId, ct);
            if (order == null)
                return NotFound(new { success = false, message = "Billing order not found for your organization." });

            // Reusing the caller-supplied payment id is how a duplicate/replay is tested; a fresh id is
            // the normal path. Both must be safe, and the UNIQUE on razorpay_payment_id makes them so.
            var paymentId = string.IsNullOrWhiteSpace(request.RazorpayPaymentId)
                ? "pay_SIM" + Guid.NewGuid().ToString("N").Substring(0, 14)
                : request.RazorpayPaymentId!.Trim();

            var eventId = string.IsNullOrWhiteSpace(request.EventId)
                ? "evt_SIM" + Guid.NewGuid().ToString("N").Substring(0, 16)
                : request.EventId!.Trim();

            var amountPaise = BillingService.ToPaise(order.Amount);
            var rawBody = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["event"] = outcome == "captured" ? "payment.captured" : "payment.failed",
                ["payload"] = new Dictionary<string, object?>
                {
                    ["payment"] = new Dictionary<string, object?>
                    {
                        ["entity"] = new Dictionary<string, object?>
                        {
                            ["id"] = paymentId,
                            ["order_id"] = order.RazorpayOrderId,
                            ["amount"] = amountPaise,
                            ["currency"] = order.Currency,
                            ["method"] = request.Method ?? "upi",
                            // Razorpay's own fee/tax on the capture — mirrored so the stored ledger
                            // row looks like a real one (~2.36% incl. GST on the fee).
                            ["fee"] = outcome == "captured" ? (long)Math.Round(amountPaise * 0.0236) : 0L,
                            ["tax"] = outcome == "captured" ? (long)Math.Round(amountPaise * 0.0036) : 0L,
                            ["created_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                            ["error_description"] = outcome == "failed" ? "Simulated failure (dev)" : null,
                        },
                    },
                },
            });

            // Sign exactly the bytes we are about to ingest, with the webhook secret (never KeySecret).
            var signature = RazorpaySignature.ComputeHex(rawBody, _options.WebhookSecret);

            var result = await _webhook.IngestAsync(rawBody, signature, eventId, ct);

            return Ok(new
            {
                success = result is WebhookIngestResult.Processed or WebhookIngestResult.Duplicate,
                result = result.ToString(),
                razorpayPaymentId = paymentId,
                eventId,
                razorpayOrderId = order.RazorpayOrderId,
                amount = order.Amount,
            });
        }
    }

    /// <summary>Dev simulator input. Payment/event ids are optional — supply them to replay a duplicate.</summary>
    public class SimulatePaymentRequest
    {
        public long BillingOrderId { get; set; }

        /// <summary>"captured" (pays + grants) or "failed" (marks the order Failed, grants nothing).</summary>
        public string? Outcome { get; set; } = "captured";

        /// <summary>Optional — reuse a previous id to test the exactly-once guard.</summary>
        public string? RazorpayPaymentId { get; set; }

        /// <summary>Optional — reuse a previous id to test duplicate-delivery short-circuiting.</summary>
        public string? EventId { get; set; }

        public string? Method { get; set; }
    }
}
