using System;
using System.Collections.Generic;
using System.Linq;
using KTransport.API.Models;
using KTransport.API.Services.Billing;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// The prepay-discount projection (ADR multi-month-billing-cycles). This is the arithmetic a
/// customer reads before paying — a wrong "Save 20%" badge is a pricing misrepresentation, not a
/// cosmetic bug — so the savings must always be derived from the same two numbers we charge
/// against, never stored alongside them.
/// </summary>
public class BillingCycleTests
{
    private static SubscriptionPlan Plan(decimal monthly) =>
        new() { Id = Guid.NewGuid(), Name = "Professional", Tier = "Professional", MonthlyPrice = monthly };

    private static SubscriptionPlanCycle Cycle(Guid planId, int months, decimal price, int order = 0) =>
        new() { SubscriptionPlanId = planId, Months = months, Price = price, IsActive = true, DisplayOrder = order };

    [Fact]
    public void Derives_the_owner_approved_ladder_for_a_2999_plan()
    {
        var plan = Plan(2999m);
        var cycles = new List<SubscriptionPlanCycle>
        {
            Cycle(plan.Id, 1, 2999m, 1),
            Cycle(plan.Id, 3, 8547m, 2),
            Cycle(plan.Id, 6, 16195m, 3),
            Cycle(plan.Id, 12, 28790m, 4),
        };

        var result = BillingService.BuildCycles(plan, cycles);

        Assert.Equal(new[] { 1, 3, 6, 12 }, result.Select(c => c.Months));
        Assert.Equal(new[] { 0, 5, 10, 20 }, result.Select(c => c.SavingsPercent));
        Assert.Equal(0m, result[0].Savings);
        Assert.Equal(2999m * 12 - 28790m, result[3].Savings);
    }

    [Fact]
    public void Per_month_price_is_the_cycle_total_divided_by_its_months()
    {
        var plan = Plan(2999m);
        var result = BillingService.BuildCycles(plan, new List<SubscriptionPlanCycle> { Cycle(plan.Id, 12, 28790m) });

        Assert.Equal(2399.17m, result.Single().PricePerMonth);
    }

    [Fact]
    public void A_plan_with_no_cycle_rows_still_offers_its_monthly_price()
    {
        // Plans seeded before cycles existed must never produce an empty picker.
        var plan = Plan(1499m);
        var result = BillingService.BuildCycles(plan, new List<SubscriptionPlanCycle>());

        var only = Assert.Single(result);
        Assert.Equal(1, only.Months);
        Assert.Equal(1499m, only.Price);
        Assert.Equal(1499m, only.PricePerMonth);
        Assert.Equal(0, only.SavingsPercent);
    }

    [Fact]
    public void Another_plans_cycles_are_never_mixed_in()
    {
        var mine = Plan(999m);
        var theirs = Plan(9999m);
        var cycles = new List<SubscriptionPlanCycle>
        {
            Cycle(mine.Id, 1, 999m),
            Cycle(theirs.Id, 12, 95990m),
        };

        var result = BillingService.BuildCycles(mine, cycles);

        Assert.Single(result);
        Assert.Equal(999m, result[0].Price);
    }

    [Fact]
    public void A_cycle_priced_above_the_monthly_run_rate_reports_no_saving_rather_than_a_negative_one()
    {
        // A deliberate premium (or a typo in a hand-edited price row) must not render as
        // "Save -8%" — the badge is suppressed and the real price still stands.
        var plan = Plan(1000m);
        var result = BillingService.BuildCycles(plan, new List<SubscriptionPlanCycle> { Cycle(plan.Id, 3, 3250m) });

        Assert.Equal(0m, result[0].Savings);
        Assert.Equal(0, result[0].SavingsPercent);
        Assert.Equal(3250m, result[0].Price);
    }

    [Fact]
    public void Savings_percent_rounds_half_away_from_zero()
    {
        var plan = Plan(1000m);
        // 3 months at 2925 = 75 off 3000 = 2.5% exactly.
        var result = BillingService.BuildCycles(plan, new List<SubscriptionPlanCycle> { Cycle(plan.Id, 3, 2925m) });

        Assert.Equal(3, result[0].SavingsPercent);
    }
}
