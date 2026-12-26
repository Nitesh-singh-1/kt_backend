using KTransport.API.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// Phase 2 (ADR razorpay-subscription-billing): registers the single permission that gates
    /// subscription checkout/refund — <c>billing.subscription.manage</c> — under the always-on
    /// <c>system</c> module, and grants it to every tenant's admin role. Data-only (no schema
    /// change), so it follows the SeedAccountingModuleMenuPermissions pattern: inline
    /// [DbContext]/[Migration] attributes, no Designer / snapshot change, idempotent via ON CONFLICT.
    /// API-only (no menu_items row). New tenants receive it automatically because
    /// TenantProvisioning grants admins every catalog permission.
    /// </summary>
    [DbContext(typeof(KTransportDbContext))]
    [Migration("20261116130000_SeedBillingSubscriptionPermission")]
    public partial class SeedBillingSubscriptionPermission : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Schema note: the RBAC clean-slate refactor (20261107191607_RbacMenuConsolidation) dropped
            // permissions.feature_key and the legacy role_permissions.role_name/permission_key mirror
            // columns. A permission now resolves structurally via module_id (+ optional page_key). This
            // is an API-only, module-level permission, so page_key stays NULL.

            // 1. Permission catalog row (module_id from the always-present 'system' module; 'Manage'
            //    is an accepted action string — cf. accounting.autoposting). Idempotent on the key.
            migrationBuilder.Sql(@"
INSERT INTO permissions (""key"", action, description, display_order, module_id)
SELECT 'billing.subscription.manage', 'Manage',
       'Purchase, renew or upgrade the tenant''s subscription plan', 1100, m.id
  FROM modules m WHERE m.code = 'system'
ON CONFLICT (""key"") DO NOTHING;");

            // 2. Grant it to every tenant's admin role (RbacRoles.TenantAdmin = 'admin'). The one-time
            //    all-permissions grant ran before this row existed, so backfill here. Idempotent via
            //    NOT EXISTS against the active (revoked_at IS NULL) partial-unique index; no ON CONFLICT
            //    target exists for a partial index. New tenants get it automatically via TenantProvisioning.
            migrationBuilder.Sql(@"
INSERT INTO role_permissions (tenant_id, role_id, permission_id, granted_at)
SELECT r.tenant_id, r.id, p.id, CURRENT_TIMESTAMP
  FROM roles r
  CROSS JOIN permissions p
 WHERE r.code = 'admin'
   AND p.""key"" = 'billing.subscription.manage'
   AND NOT EXISTS (
     SELECT 1 FROM role_permissions rp
      WHERE rp.tenant_id = r.tenant_id
        AND rp.role_id = r.id
        AND rp.permission_id = p.id
        AND rp.revoked_at IS NULL
   );");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM role_permissions rp
 USING permissions p
 WHERE rp.permission_id = p.id
   AND p.""key"" = 'billing.subscription.manage';");
            migrationBuilder.Sql("DELETE FROM permissions WHERE \"key\" = 'billing.subscription.manage';");
        }
    }
}
