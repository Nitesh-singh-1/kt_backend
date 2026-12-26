using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Services.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KTransport.API.Controllers
{
    /// <summary>
    /// Razorpay webhook sink. ANONYMOUS by design — Razorpay cannot send a JWT; the request is
    /// authenticated by its HMAC signature over the raw body (ADR razorpay-subscription-billing §7).
    /// Intentionally outside tenant context, [RequireFeature], and [EnforceUsageLimit].
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/billing")]
    public class BillingWebhookController : ControllerBase
    {
        private readonly IBillingWebhookService _webhook;

        public BillingWebhookController(IBillingWebhookService webhook)
        {
            _webhook = webhook;
        }

        [HttpPost("webhook")]
        public async Task<IActionResult> Receive(CancellationToken ct)
        {
            // Read the EXACT raw body for signature verification — never a model-bound/re-serialized
            // object. No [FromBody] parameter is declared, so the stream is intact here.
            string rawBody;
            using (var reader = new StreamReader(Request.Body))
            {
                rawBody = await reader.ReadToEndAsync(ct);
            }

            var signature = Request.Headers["X-Razorpay-Signature"].ToString();
            var eventId = Request.Headers["X-Razorpay-Event-Id"].ToString();

            var result = await _webhook.IngestAsync(rawBody, signature, eventId, ct);

            return result switch
            {
                WebhookIngestResult.Processed => Ok(new { status = "ok" }),
                WebhookIngestResult.Duplicate => Ok(new { status = "duplicate" }),
                WebhookIngestResult.SignatureInvalid => BadRequest(new { status = "invalid_signature" }),
                _ => StatusCode(500, new { status = "error" }), // Razorpay retries on 5xx
            };
        }
    }
}
