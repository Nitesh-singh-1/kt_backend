using System;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace KTransport.API.Services
{
    public class TenantContext : ITenantContext
    {
        public static readonly Guid DefaultTenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        private readonly IHttpContextAccessor _httpContextAccessor;
        private Guid? _explicitTenantId;

        public TenantContext(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        public Guid CurrentTenantId
        {
            get
            {
                if (_explicitTenantId.HasValue && _explicitTenantId.Value != Guid.Empty)
                {
                    return _explicitTenantId.Value;
                }

                var httpContext = _httpContextAccessor.HttpContext;
                if (httpContext != null)
                {
                    // 1. Try to get tenant_id from JWT claims — the ONLY trusted source
                    //    for an authenticated caller (AUTHORIZATION.md Rule 3).
                    var tenantClaim = httpContext.User?.FindFirst("tenant_id")?.Value
                                      ?? httpContext.User?.FindFirst("TenantId")?.Value;

                    if (!string.IsNullOrEmpty(tenantClaim) && Guid.TryParse(tenantClaim, out var claimTenantId))
                    {
                        return claimTenantId;
                    }
                }

                // 2. No trusted tenant. Deliberately NOT the X-Tenant-ID header and NOT the demo
                //    tenant: both were cross-tenant vectors. The header let an unauthenticated
                //    caller name ANY tenant and have the request run inside it (proven: anonymous
                //    POST /auth/register with X-Tenant-ID minted a working login in a victim
                //    tenant), and falling back to DefaultTenantId silently ran stray anonymous
                //    requests against the demo tenant's real data.
                //
                //    Guid.Empty matches no tenant, so every tenant-scoped query returns nothing
                //    and ApplyTenantId cannot stamp a real tenant onto a new row. Anonymous
                //    endpoints that legitimately need a tenant must take it explicitly (a path
                //    parameter, an org code, or SetTenantId after resolving it server-side) —
                //    see BillingWebhookService and ConfigurationController.GetPublicConfig.
                return Guid.Empty;
            }
        }

        public bool HasTenant => CurrentTenantId != Guid.Empty;

        public void SetTenantId(Guid tenantId)
        {
            _explicitTenantId = tenantId;
        }
    }
}
