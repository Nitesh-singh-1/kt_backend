using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// Widens the gst_rules uniqueness key to include the two exemption dimensions.
    ///
    /// AddGstGoodsCategoryAndFreightCeiling added goods_category and max_freight_amount so the
    /// engine could express "exempt because of what is carried" and "exempt below an amount".
    /// It did not touch ix_gst_rules_tuple_effective, which still keyed only the seven
    /// categorical columns plus effective_from — so a goods-specific rule and the general rule
    /// for the same tuple collided on insert. The narrower-rule-wins behaviour the repository
    /// implements was therefore impossible to store, and seeding failed with a 23505.
    ///
    /// Written as raw SQL rather than CreateIndex because of NULLS NOT DISTINCT (Postgres 15+),
    /// which EF Core cannot express. Both new columns are nullable and NULL is the common case
    /// ("applies to any goods, any amount"). Under Postgres' default NULLS DISTINCT every NULL
    /// compares unequal, so two byte-identical general rules for one tuple would both insert
    /// happily and the engine would then raise an ambiguous-match error at calculation time —
    /// turning a clean insert-time rejection into a failure that only appears when a customer is
    /// being billed. NULLS NOT DISTINCT keeps the constraint doing its job.
    /// </summary>
    public partial class WidenGstRuleUniqueIndexWithExemptionDimensions : Migration
    {
        private const string TupleColumns =
            "service_type, provider_is_gta, issues_consignment_note, provider_gst_registered, "
            + "gta_tax_scheme, recipient_category, pos_relation";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_gst_rules_tuple_effective;");
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ix_gst_rules_tuple_effective ON gst_rules ("
                + TupleColumns + ", goods_category, max_freight_amount, effective_from"
                + ") NULLS NOT DISTINCT;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Reverting narrows the key again, so any goods- or amount-specific rule that shares a
            // tuple with a general rule becomes a duplicate. Delete the narrowing rules first.
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_gst_rules_tuple_effective;");
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ix_gst_rules_tuple_effective ON gst_rules ("
                + TupleColumns + ", effective_from);");
        }
    }
}
