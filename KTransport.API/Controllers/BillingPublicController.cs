using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.DTOs;
using KTransport.API.Services.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KTransport.API.Controllers
{
    /// <summary>
    /// Anonymous, pre-signup billing reads for the public pricing page. Read-only and tenant-agnostic:
    /// it exposes nothing but the published plan catalogue (names and list prices are marketing data
    /// a prospect must see before signing up). Rate-limited like the other anonymous endpoints.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/billing/public")]
    [EnableRateLimiting("AuthPolicy")]
    public class BillingPublicController : ControllerBase
    {
        private readonly IBillingService _billing;

        public BillingPublicController(IBillingService billing)
        {
            _billing = billing;
        }

        /// <summary>Active, payable plans for the logged-out pricing page.</summary>
        [HttpGet("plans")]
        public async Task<ActionResult<List<BillingPlanDto>>> GetPlans(CancellationToken ct)
            => Ok(await _billing.GetPublicPlansAsync(ct));
    }
}
