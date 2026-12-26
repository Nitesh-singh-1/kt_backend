using System;
using System.Threading.Tasks;
using KTransport.API.Data;
using KTransport.API.Models.Gst;
using KTransport.API.Services.Gst;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// GTA exemptions turn on WHAT is being carried and, historically, on how small the freight was
/// — neither of which the rule tuple could express, so every consignment resolved to a taxable
/// rule no matter the goods. GstRule gained two optional narrowing dimensions (goods category
/// and an inclusive freight ceiling) and GstRuleRepository now prefers the narrower row.
///
/// These tests pin the resolution order, because it decides which rate a customer is charged and
/// the stored audit replays it: the same input must always resolve to the same rule.
/// </summary>
public class GstRuleSpecificityTests
{
    private static readonly DateOnly OnDate = new(2026, 6, 1);

    private static KTransportDbContext NewDb() =>
        new(new DbContextOptionsBuilder<KTransportDbContext>()
            .UseInMemoryDatabase($"GstRules_{Guid.NewGuid():N}")
            .Options);

    /// <summary>A GTA road-transport rule for the standard tuple, varying only what we are testing.</summary>
    private static GstRule Rule(
        GstTaxTreatment treatment,
        decimal? gstRate = null,
        GoodsCategory? goods = null,
        decimal? maxFreight = null,
        DateOnly? from = null)
        => new()
        {
            Id = Guid.NewGuid(),
            ServiceType = GstServiceType.GtaRoadTransport,
            ProviderIsGta = true,
            IssuesConsignmentNote = true,
            ProviderGstRegistered = true,
            GtaTaxScheme = GtaTaxScheme.Fcm5NoItc,
            RecipientCategory = RecipientCategory.RegisteredBusiness,
            PosRelation = PosRelation.IntraState,
            GoodsCategory = goods,
            MaxFreightAmount = maxFreight,
            TaxTreatment = treatment,
            GstRate = gstRate,
            Active = true,
            EffectiveFrom = from ?? new DateOnly(2024, 1, 1),
        };

    private static Task<GstRule?> Resolve(
        GstRuleRepository repo, GoodsCategory? goods = null, decimal? freight = null)
        => repo.FindOneAsync(
            GstServiceType.GtaRoadTransport,
            providerIsGta: true,
            issuesConsignmentNote: true,
            providerGstRegistered: true,
            gtaTaxScheme: GtaTaxScheme.Fcm5NoItc,
            recipientCategory: RecipientCategory.RegisteredBusiness,
            posRelation: PosRelation.IntraState,
            onDate: OnDate,
            goodsCategory: goods,
            freightAmount: freight);

    [Fact]
    public async Task General_rule_still_resolves_when_no_narrowing_rules_exist()
    {
        // Guards the compatibility promise: rules written before these dimensions existed
        // leave both NULL and must keep matching exactly as they did.
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        await db.SaveChangesAsync();

        var hit = await Resolve(new GstRuleRepository(db), GoodsCategory.General, 10_000m);

        Assert.NotNull(hit);
        Assert.Equal(GstTaxTreatment.ForwardCharge, hit!.TaxTreatment);
    }

    [Fact]
    public async Task Goods_specific_exemption_beats_the_general_taxable_rule()
    {
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        db.GstRules.Add(Rule(GstTaxTreatment.Exempt, goods: GoodsCategory.AgriculturalProduce));
        await db.SaveChangesAsync();

        var hit = await Resolve(new GstRuleRepository(db), GoodsCategory.AgriculturalProduce, 10_000m);

        Assert.NotNull(hit);
        Assert.Equal(GstTaxTreatment.Exempt, hit!.TaxTreatment);
        Assert.Equal(GoodsCategory.AgriculturalProduce, hit.GoodsCategory);
    }

    [Fact]
    public async Task Goods_specific_exemption_does_not_leak_to_other_goods()
    {
        // The whole point of the dimension: exempting agricultural produce must not quietly
        // exempt a load of machinery on the same lane.
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        db.GstRules.Add(Rule(GstTaxTreatment.Exempt, goods: GoodsCategory.AgriculturalProduce));
        await db.SaveChangesAsync();

        var hit = await Resolve(new GstRuleRepository(db), GoodsCategory.General, 10_000m);

        Assert.NotNull(hit);
        Assert.Equal(GstTaxTreatment.ForwardCharge, hit!.TaxTreatment);
        Assert.Null(hit.GoodsCategory);
    }

    [Fact]
    public async Task Freight_ceiling_applies_at_or_below_the_bound_and_not_above_it()
    {
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        db.GstRules.Add(Rule(GstTaxTreatment.Exempt, maxFreight: 1500m));
        await db.SaveChangesAsync();
        var repo = new GstRuleRepository(db);

        Assert.Equal(GstTaxTreatment.Exempt, (await Resolve(repo, GoodsCategory.General, 1500m))!.TaxTreatment);
        Assert.Equal(GstTaxTreatment.Exempt, (await Resolve(repo, GoodsCategory.General, 900m))!.TaxTreatment);
        Assert.Equal(GstTaxTreatment.ForwardCharge, (await Resolve(repo, GoodsCategory.General, 1500.01m))!.TaxTreatment);
    }

    [Fact]
    public async Task Tightest_ceiling_wins_when_several_bands_could_apply()
    {
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.12m, maxFreight: 1500m));
        db.GstRules.Add(Rule(GstTaxTreatment.Exempt, maxFreight: 750m));
        await db.SaveChangesAsync();
        var repo = new GstRuleRepository(db);

        // 700 is inside both bands — the narrower 750 row must win.
        Assert.Equal(GstTaxTreatment.Exempt, (await Resolve(repo, GoodsCategory.General, 700m))!.TaxTreatment);
        // 1000 is only inside the 1500 band.
        var mid = await Resolve(repo, GoodsCategory.General, 1000m);
        Assert.Equal(0.12m, mid!.GstRate);
    }

    [Fact]
    public async Task Goods_category_outranks_a_freight_ceiling()
    {
        // Both narrow; the goods dimension is the more specific statement about the supply.
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m, maxFreight: 2000m));
        db.GstRules.Add(Rule(GstTaxTreatment.Exempt, goods: GoodsCategory.ReliefMaterial));
        await db.SaveChangesAsync();

        var hit = await Resolve(new GstRuleRepository(db), GoodsCategory.ReliefMaterial, 500m);

        Assert.Equal(GstTaxTreatment.Exempt, hit!.TaxTreatment);
    }

    [Fact]
    public async Task A_ceiling_rule_is_skipped_when_no_freight_amount_is_supplied()
    {
        // A ceiling cannot be shown to apply without an amount, so it must not be guessed at.
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        db.GstRules.Add(Rule(GstTaxTreatment.Exempt, maxFreight: 1500m));
        await db.SaveChangesAsync();

        var hit = await Resolve(new GstRuleRepository(db), GoodsCategory.General, freight: null);

        Assert.Equal(GstTaxTreatment.ForwardCharge, hit!.TaxTreatment);
    }

    [Fact]
    public async Task Withdrawing_a_threshold_is_a_date_change_not_a_code_change()
    {
        // The reason thresholds are data: closing EffectiveTo must make the supply taxable
        // again from that date, while an earlier transaction still replays as exempt.
        await using var db = NewDb();
        db.GstRules.Add(Rule(GstTaxTreatment.ForwardCharge, 0.05m));
        var threshold = Rule(GstTaxTreatment.Exempt, maxFreight: 1500m);
        threshold.EffectiveTo = new DateOnly(2026, 3, 31);
        db.GstRules.Add(threshold);
        await db.SaveChangesAsync();
        var repo = new GstRuleRepository(db);

        // OnDate (2026-06-01) is after withdrawal ⇒ taxable.
        Assert.Equal(GstTaxTreatment.ForwardCharge, (await Resolve(repo, GoodsCategory.General, 900m))!.TaxTreatment);

        // A transaction dated before withdrawal still resolves to the exemption.
        var historical = await repo.FindOneAsync(
            GstServiceType.GtaRoadTransport, true, true, true,
            GtaTaxScheme.Fcm5NoItc, RecipientCategory.RegisteredBusiness, PosRelation.IntraState,
            onDate: new DateOnly(2026, 1, 15),
            goodsCategory: GoodsCategory.General, freightAmount: 900m);
        Assert.Equal(GstTaxTreatment.Exempt, historical!.TaxTreatment);
    }
}
