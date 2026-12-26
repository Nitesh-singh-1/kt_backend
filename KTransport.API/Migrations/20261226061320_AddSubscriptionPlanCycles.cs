using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KTransport.API.Migrations
{
    /// <summary>
    /// Multi-month billing cycles with prepay discounts.
    /// See ADR .agent/specs/decisions/multi-month-billing-cycles.md.
    ///
    /// Hand-written on purpose: the scaffolder could not compute a delta here because the
    /// preceding data-only migrations in this chain carry no Designer/BuildTargetModel, so it
    /// emitted the entire schema. The model snapshot IS correct and was left as generated.
    ///
    /// Three steps, all additive and re-runnable:
    ///   1. billing_orders.cycle_months — DEFAULT 1, so every historical order keeps granting
    ///      exactly the one month it paid for. No backfill needed.
    ///   2. subscription_plan_cycles — one row per purchasable duration of a plan.
    ///   3. Seed 1 / 3 / 6 / 12 months for every active, payable plan at the owner-approved
    ///      ladder: 0% / 5% / 10% / 20%, rounded to the rupee.
    /// </summary>
    public partial class AddSubscriptionPlanCycles : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ── 1. What each order bought ────────────────────────────────────────────────
            migrationBuilder.Sql(@"
ALTER TABLE billing_orders
    ADD COLUMN IF NOT EXISTS cycle_months integer NOT NULL DEFAULT 1;
");

            // ── 2. Purchasable durations ─────────────────────────────────────────────────
            migrationBuilder.Sql(@"
CREATE TABLE IF NOT EXISTS subscription_plan_cycles (
    id                   uuid           NOT NULL,
    subscription_plan_id uuid           NOT NULL,
    months               integer        NOT NULL,
    price                numeric(14,2)  NOT NULL,
    is_active            boolean        NOT NULL DEFAULT TRUE,
    display_order        integer        NOT NULL DEFAULT 0,
    created_at           timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at           timestamp without time zone NULL,
    CONSTRAINT subscription_plan_cycles_pkey PRIMARY KEY (id),
    CONSTRAINT fk_subscription_plan_cycles_plan FOREIGN KEY (subscription_plan_id)
        REFERENCES subscription_plans (id) ON DELETE CASCADE
);
");

            // One price per (plan, duration) — a duplicate would make the charge ambiguous.
            migrationBuilder.Sql(@"
CREATE UNIQUE INDEX IF NOT EXISTS subscription_plan_cycles_plan_months_uq
    ON subscription_plan_cycles (subscription_plan_id, months);
");

            // ── 3. Seed the ladder ───────────────────────────────────────────────────────
            // Guarded by NOT EXISTS so re-running, or running after a plan was priced by hand,
            // never overwrites a deliberate price.
            migrationBuilder.Sql(@"
INSERT INTO subscription_plan_cycles (id, subscription_plan_id, months, price, is_active, display_order, created_at)
SELECT gen_random_uuid(), p.id, c.months,
       ROUND(p.monthly_price * c.months * (1 - c.discount), 0),
       TRUE, c.ord, CURRENT_TIMESTAMP
FROM subscription_plans p
CROSS JOIN (VALUES
    (1,  0.00, 1),
    (3,  0.05, 2),
    (6,  0.10, 3),
    (12, 0.20, 4)
) AS c(months, discount, ord)
WHERE p.is_active = TRUE
  AND p.monthly_price > 0
  AND NOT EXISTS (
      SELECT 1 FROM subscription_plan_cycles e
      WHERE e.subscription_plan_id = p.id AND e.months = c.months
  );
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS subscription_plan_cycles;");
            migrationBuilder.Sql("ALTER TABLE billing_orders DROP COLUMN IF EXISTS cycle_months;");
        }
    }
}
