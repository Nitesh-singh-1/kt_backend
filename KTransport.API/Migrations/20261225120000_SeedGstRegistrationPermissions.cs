using KTransport.API.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// Security hardening: the GST Registrations area shipped with NO permission at all.
    ///
    /// Two consequences, both fixed here. (1) Its read endpoints sat behind a bare [Authorize],
    /// so any authenticated tenant user — including one with zero granted permissions — could
    /// read the organization's GSTINs and GST profile history. (2) Its menu item
    /// (<c>system.gst_registrations</c>) could never appear for anyone, because
    /// MenuCatalogService only shows a child whose key matches some effective permission's
    /// page_key, and no permission carried that page_key.
    ///
    /// Registers view/edit under the always-on <c>system</c> module with
    /// <c>page_key = 'system.gst_registrations'</c> (so the nav reconcile and the page guard both
    /// resolve), and grants them to every tenant's admin role. Data-only — no schema change — so
    /// it follows the SeedBillingSubscriptionPermission pattern: inline [DbContext]/[Migration]
    /// attributes, no Designer/snapshot change, idempotent. New tenants get these automatically
    /// because TenantProvisioning grants admins every catalog permission.
    /// </summary>
    [DbContext(typeof(KTransportDbContext))]
    [Migration("20261225120000_SeedGstRegistrationPermissions")]
    public partial class SeedGstRegistrationPermissions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Current permissions shape after the RBAC clean-slate refactor:
            // (id, key, action, description, display_order, module_id, page_key) — no feature_key.
            migrationBuilder.Sql(@"
INSERT INTO permissions (""key"", action, description, display_order, module_id, page_key)
SELECT v.key, v.action, v.description, v.display_order, m.id, 'system.gst_registrations'
  FROM modules m
  CROSS JOIN (VALUES
      ('system.gst_registrations.view', 'View', 'View the organization''s GST registrations and GST profiles', 1200),
      ('system.gst_registrations.edit', 'Edit', 'Add, update or deactivate GST registrations and GST profiles', 1201)
  ) AS v(key, action, description, display_order)
 WHERE m.code = 'system'
ON CONFLICT (""key"") DO NOTHING;");

            // Grant both to every tenant's admin role. Idempotent via NOT EXISTS against the
            // active (revoked_at IS NULL) partial-unique index — a partial index is not a valid
            // ON CONFLICT target.
            migrationBuilder.Sql(@"
INSERT INTO role_permissions (tenant_id, role_id, permission_id, granted_at)
SELECT r.tenant_id, r.id, p.id, CURRENT_TIMESTAMP
  FROM roles r
  CROSS JOIN permissions p
 WHERE r.code = 'admin'
   AND p.""key"" IN ('system.gst_registrations.view', 'system.gst_registrations.edit')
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
   AND p.""key"" IN ('system.gst_registrations.view', 'system.gst_registrations.edit');");
            migrationBuilder.Sql(@"
DELETE FROM permissions
 WHERE ""key"" IN ('system.gst_registrations.view', 'system.gst_registrations.edit');");
        }
    }
}
