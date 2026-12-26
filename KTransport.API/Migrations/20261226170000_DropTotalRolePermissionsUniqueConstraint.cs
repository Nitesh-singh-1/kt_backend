using KTransport.API.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// Drops uq_role_permissions_role_perm — a UNIQUE (role_id, permission_id) with no WHERE
    /// clause, added by 20261013220000 purely to stop duplicate rows.
    ///
    /// It contradicts the revoke model this table is built on. Revoking a permission sets
    /// revoked_at rather than deleting the row, and the partial index
    /// role_permissions_tenant_role_perm_key — UNIQUE (tenant_id, role_id, permission_id)
    /// WHERE revoked_at IS NULL — already prevents two *live* grants of the same permission.
    /// The total constraint additionally forbids re-granting anything that was ever revoked,
    /// because the revoked row keeps occupying the (role_id, permission_id) slot for good.
    ///
    /// That made TenantProvisioning.SeedRolePermissionsAsync throw: it correctly skips only
    /// grants that are live (revoked_at IS NULL), so on a tenant with revoked rows it tried to
    /// insert a replacement and hit this constraint. Because the billing grant runs inside the
    /// webhook/reconciliation transaction, the violation rolled the whole thing back — payment
    /// row, order status and entitlement — and the caller logged it as a lost idempotency race.
    /// A captured payment therefore granted nothing, on a tenant that had ever had a permission
    /// revoked, with only an INFO-level log to show for it.
    ///
    /// Dropping it loses no protection: the partial index covers live duplicates, which is the
    /// only duplicate that means anything here.
    ///
    /// Idempotent. Safe to re-run.
    /// </summary>
    [DbContext(typeof(KTransportDbContext))]
    [Migration("20261226170000_DropTotalRolePermissionsUniqueConstraint")]
    public partial class DropTotalRolePermissionsUniqueConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
ALTER TABLE role_permissions DROP CONSTRAINT IF EXISTS uq_role_permissions_role_perm;
-- The same name may exist as a bare index rather than a constraint on some databases.
DROP INDEX IF EXISTS uq_role_permissions_role_perm;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Re-creating it would reintroduce the defect, and it can only succeed on data that
            // has no revoked rows, so this is guarded rather than unconditional.
            migrationBuilder.Sql(@"
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'uq_role_permissions_role_perm')
     AND NOT EXISTS (
       SELECT 1 FROM role_permissions r
       WHERE r.revoked_at IS NOT NULL
         AND EXISTS (SELECT 1 FROM role_permissions b
                     WHERE b.role_id = r.role_id AND b.permission_id = r.permission_id
                       AND b.id <> r.id)
     )
  THEN
    ALTER TABLE role_permissions
      ADD CONSTRAINT uq_role_permissions_role_perm UNIQUE (role_id, permission_id);
  END IF;
END $$;
");
        }
    }
}
