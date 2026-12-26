using KTransport.API.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// TASK-008 — surfaces the tenant-facing "Subscription &amp; Billing" page (/subscription)
    /// in the nav. Nests a "system.subscription" menu_items row under the existing "system"
    /// row and inherits its module_id, gated by the billing.subscription.manage permission
    /// seeded in 20261116130000_SeedBillingSubscriptionPermission. Mirrors the
    /// AddGstRegistrationsMenuItem pattern: idempotent (ON CONFLICT (key) DO NOTHING), and a
    /// no-op where "system" is absent.
    /// </summary>
    [DbContext(typeof(KTransportDbContext))]
    [Migration("20261117100000_AddSubscriptionMenuItem")]
    public partial class AddSubscriptionMenuItem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
INSERT INTO menu_items
    (key, parent_id, title, path, icon, permission_key, badge, display_order, visibility_rule, is_active, module_id)
SELECT 'system.subscription', p.id, 'Subscription & Billing', '/subscription',
       'cog', 'billing.subscription.manage', NULL, 7, NULL, true, p.module_id
  FROM menu_items p
 WHERE p.key = 'system'
ON CONFLICT (key) DO NOTHING;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM menu_items WHERE key = 'system.subscription';");
        }
    }
}
