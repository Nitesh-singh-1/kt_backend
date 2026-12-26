using KTransport.API.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// TASK-008 — makes the "system.subscription" menu row actually appear. The nav engine
    /// (MenuCatalogService.BuildMenuFromTablesAsync) shows a CHILD menu item only when an
    /// effective permission's page_key equals that item's key. The billing.subscription.manage
    /// permission was seeded module-level (page_key NULL), and the runtime catalog reconcile only
    /// derives page_key when "key minus action" matches a child menu key — 'billing.subscription'
    /// ≠ 'system.subscription' — so it stayed NULL and the item was filtered out.
    ///
    /// Pin it explicitly to the 'system.subscription' page. Runs in order on both existing and
    /// fresh databases (after the permission + menu rows exist); the boot reconcile only fills
    /// NULL page_keys, so it never overrides this. Idempotent (guarded on NULL).
    /// </summary>
    [DbContext(typeof(KTransportDbContext))]
    [Migration("20261117110000_WireSubscriptionPagePermission")]
    public partial class WireSubscriptionPagePermission : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE permissions
   SET page_key = 'system.subscription'
 WHERE ""key"" = 'billing.subscription.manage'
   AND page_key IS NULL;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE permissions
   SET page_key = NULL
 WHERE ""key"" = 'billing.subscription.manage'
   AND page_key = 'system.subscription';");
        }
    }
}
