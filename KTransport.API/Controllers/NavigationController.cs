using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using KTransport.API.Authorization;
using KTransport.API.Common;
using KTransport.API.Data;
using KTransport.API.DTOs;
using KTransport.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KTransport.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class NavigationController : ControllerBase
    {
        private readonly INavigationService _navService;
        private readonly ITenantContext _tenantContext;
        private readonly KTransportDbContext _context;
        private readonly IFeatureAuthorizationService _authService;

        public NavigationController(
            INavigationService navService, 
            ITenantContext tenantContext,
            KTransportDbContext context,
            IFeatureAuthorizationService authService)
        {
            _navService = navService;
            _tenantContext = tenantContext;
            _context = context;
            _authService = authService;
        }

        /// <summary>
        /// Get the dynamic hierarchical menu configured for the active tenant and caller's role / user assignment.
        /// </summary>
        [HttpGet("menu")]
        [Authorize]
        public async Task<ActionResult<List<DynamicMenuItemDto>>> GetMenu()
        {
            var (tenantId, role, userIdOrName) = ResolveCaller();
            if (tenantId == Guid.Empty) return Forbid();

            var menu = await _navService.GetDynamicMenuAsync(tenantId, role, userIdOrName);
            return Ok(menu);
        }

        /// <summary>
        /// Get active permission keys for the caller (for UI element gating and route protection).
        /// </summary>
        [HttpGet("permissions")]
        [Authorize]
        public async Task<ActionResult<List<string>>> GetPermissions()
        {
            var (tenantId, role, userIdOrName) = ResolveCaller();
            if (tenantId == Guid.Empty) return Forbid();

            var permissions = await _navService.GetUserPermissionsAsync(tenantId, role, userIdOrName);
            return Ok(permissions);
        }

        /// <summary>
        /// The caller's tenant, role and identity, taken ONLY from verified JWT claims.
        ///
        /// Both of these endpoints used to be [AllowAnonymous] and defaulted a missing role claim
        /// to <c>"admin"</c>. That meant an unauthenticated request (with X-Tenant-ID naming any
        /// tenant) was answered as though it came from that tenant's administrator, and any token
        /// lacking a role claim silently escalated to admin. There is no safe default for "who is
        /// asking": an unresolvable caller gets Guid.Empty and is refused by the callers above.
        /// </summary>
        private (Guid tenantId, string role, string? userIdOrName) ResolveCaller()
        {
            var tenantId = _tenantContext.CurrentTenantId;

            var role = User.FindFirst(ClaimTypes.Role)?.Value
                       ?? User.FindFirst("role")?.Value
                       ?? string.Empty;

            var userIdOrName = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                               ?? User.FindFirst(ClaimTypes.Name)?.Value
                               ?? User.FindFirst("sub")?.Value;

            return (tenantId, role, userIdOrName);
        }

        /// <summary>
        /// Get all registered users for active tenant to configure dedicated page assignments (Super User only).
        /// </summary>
        [HttpGet("/api/configuration/users")]
        [Authorize]
        [RequireSuperUser]
        public async Task<IActionResult> GetTenantUsers()
        {
            var tenantId = _tenantContext.CurrentTenantId;
            var users = await _context.Users
                .Where(u => u.TenantId == tenantId)
                .Select(u => new
                {
                    u.Id,
                    u.Username,
                    u.FullName,
                    u.Role,
                    u.Mobile,
                    u.IsActive
                })
                .OrderBy(u => u.FullName)
                .ToListAsync();

            return Ok(users);
        }

        /// <summary>
        /// Get all onboarded clients/tenants (for multi-tenant administration - Super User only).
        /// </summary>
        [HttpGet("/api/configuration/tenants")]
        [Authorize]
        public async Task<IActionResult> GetAllTenants()
        {
            if (_authService.IsPlatformAdmin(User))
            {
                var tenants = await _context.Tenants
                    .IgnoreQueryFilters()
                    .Select(t => new
                    {
                        t.Id,
                        t.Name,
                        t.Code,
                        t.IsActive,
                        t.CreatedAt
                    })
                    .OrderBy(t => t.Name)
                    .ToListAsync();

                return Ok(tenants);
            }

            var currentTenantId = _tenantContext.CurrentTenantId;
            var currentTenant = await _context.Tenants
                .IgnoreQueryFilters()
                .Where(t => t.Id == currentTenantId)
                .Select(t => new
                {
                    t.Id,
                    t.Name,
                    t.Code,
                    t.IsActive,
                    t.CreatedAt
                })
                .ToListAsync();

            return Ok(currentTenant);
        }

        /// <summary>
        /// Get the full menu, pages, and sub-reports entitlement catalog for current authenticated tenant (Super User only).
        /// </summary>
        [HttpGet("/api/configuration/menu-entitlements")]
        [Authorize]
        [RequireSuperUser]
        public async Task<ActionResult<TenantMenuEntitlementsDto>> GetEntitlements()
        {
            var tenantId = _tenantContext.CurrentTenantId;
            var entitlements = await _navService.GetTenantMenuEntitlementsAsync(tenantId);
            return Ok(entitlements);
        }

        /// <summary>
        /// Get menu, pages, and sub-reports entitlement catalog for a specific tenant ID (Super User only).
        /// </summary>
        [HttpGet("/api/configuration/tenants/{tenantId:guid}/menu-entitlements")]
        [Authorize]
        [RequirePlatformAdmin]
        public async Task<ActionResult<TenantMenuEntitlementsDto>> GetEntitlementsForTenant(Guid tenantId)
        {
            var entitlements = await _navService.GetTenantMenuEntitlementsAsync(tenantId);
            return Ok(entitlements);
        }

        /// <summary>
        /// Update menu, page, and report entitlements for the current tenant (Super User only).
        /// </summary>
        // Locked to the platform operator: a tenant must NEVER be able to expand its own entitlement
        // set (that is what it paid for). Tenant self-service config lives on ConfigurationController
        // (branding/numbering/tax/workflows); paid-feature DISTRIBUTION to sub-users lives on UsersController.
        [HttpPut("/api/configuration/menu-entitlements")]
        [Authorize]
        [RequirePlatformAdmin]
        public async Task<ActionResult<TenantMenuEntitlementsDto>> UpdateEntitlements([FromBody] TenantMenuEntitlementsDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var tenantId = _tenantContext.CurrentTenantId;
            var updated = await _navService.UpdateTenantMenuEntitlementsAsync(tenantId, dto);
            return Ok(updated);
        }

        /// <summary>
        /// Update menu, page, and report entitlements for a specific tenant ID (Super User only).
        /// </summary>
        [HttpPut("/api/configuration/tenants/{tenantId:guid}/menu-entitlements")]
        [Authorize]
        [RequirePlatformAdmin]
        public async Task<ActionResult<TenantMenuEntitlementsDto>> UpdateEntitlementsForTenant(Guid tenantId, [FromBody] TenantMenuEntitlementsDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var updated = await _navService.UpdateTenantMenuEntitlementsAsync(tenantId, dto);
            return Ok(updated);
        }
    }
}
