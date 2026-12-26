using System;
using System.Linq;
using System.Threading.Tasks;
using KTransport.API.Data;
using KTransport.API.Models.Gst;
using KTransport.API.Services.Gst;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// The GST engine is table-driven, so a deployment with an empty gst_rules table cannot price a
/// single consignment — it throws for every calculation. GstRuleSeeder fills that gap in
/// Development and warns everywhere else.
///
/// Two things have to hold, and neither is obvious from reading the seeder:
///
///   1. Nothing is auto-seeded outside Development. Unverified tax rates must never end up
///      behind real invoices just because someone deployed to a fresh database.
///
///   2. The rules it does write actually resolve. A seed that leaves two equally-specific rows
///      matching the same supply is worse than no seed at all: the engine would pick one
///      arbitrarily and the rate a customer is charged would depend on row order.
/// </summary>
public class GstRuleSeederTests
{
    private static readonly DateOnly OnDate = new(2026, 6, 1);

    private static KTransportDbContext NewDb() =>
        new(new DbContextOptionsBuilder<KTransportDbContext>()
            .UseInMemoryDatabase($"GstSeeder_{Guid.NewGuid():N}")
            .Options);

    [Fact]
    public async Task Outside_development_an_empty_table_is_left_empty()
    {
        using var db = NewDb();

        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: false, NullLogger.Instance);

        Assert.Empty(await db.GstRules.ToListAsync());
    }

    [Fact]
    public async Task Development_seeds_a_starter_set_when_the_table_is_empty()
    {
        using var db = NewDb();

        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: true, NullLogger.Instance);

        var rules = await db.GstRules.ToListAsync();
        Assert.NotEmpty(rules);
        // Every seeded row must advertise itself as unverified, because the platform-admin rule
        // screen shows this text and an operator has to be able to tell seed data from real law.
        Assert.All(rules, r => Assert.Contains("LOCAL-TEST-SEED", r.NotificationReference ?? ""));
    }

    [Fact]
    public async Task Seeding_twice_does_not_duplicate_rules()
    {
        using var db = NewDb();

        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: true, NullLogger.Instance);
        var afterFirst = await db.GstRules.CountAsync();
        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: true, NullLogger.Instance);

        Assert.Equal(afterFirst, await db.GstRules.CountAsync());
    }

    [Fact]
    public async Task An_operators_own_rules_are_never_touched()
    {
        using var db = NewDb();
        db.GstRules.Add(new GstRule
        {
            Id = Guid.NewGuid(),
            ServiceType = GstServiceType.GtaRoadTransport,
            ProviderIsGta = true,
            IssuesConsignmentNote = true,
            ProviderGstRegistered = true,
            GtaTaxScheme = GtaTaxScheme.Fcm5NoItc,
            RecipientCategory = RecipientCategory.RegisteredBusiness,
            PosRelation = PosRelation.IntraState,
            TaxTreatment = GstTaxTreatment.ForwardCharge,
            GstRate = 0.05m,
            NotificationReference = "Operator's own verified rule",
            EffectiveFrom = new DateOnly(2024, 1, 1),
            Active = true,
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: true, NullLogger.Instance);

        var only = Assert.Single(await db.GstRules.ToListAsync());
        Assert.Equal("Operator's own verified rule", only.NotificationReference);
    }

    /// <summary>
    /// The shapes a booking actually produces must each resolve to exactly one rule. The
    /// repository raises on an ambiguous match, so a passing call here proves the seed is
    /// unambiguous for that tuple as well as present.
    /// </summary>
    [Theory]
    // Plain taxable freight, both schemes, both place-of-supply relations.
    [InlineData(GstServiceType.GtaRoadTransport, GtaTaxScheme.Fcm5NoItc, RecipientCategory.RegisteredBusiness, PosRelation.IntraState, GoodsCategory.General, GstTaxTreatment.ForwardCharge)]
    [InlineData(GstServiceType.GtaRoadTransport, GtaTaxScheme.Fcm5NoItc, RecipientCategory.RegisteredBusiness, PosRelation.InterState, GoodsCategory.General, GstTaxTreatment.ForwardCharge)]
    [InlineData(GstServiceType.GtaRoadTransport, GtaTaxScheme.Fcm12WithItc, RecipientCategory.UnregisteredBusiness, PosRelation.IntraState, GoodsCategory.General, GstTaxTreatment.ForwardCharge)]
    // Reverse charge — the recipient pays, so the supply carries no rate.
    [InlineData(GstServiceType.GtaRoadTransport, GtaTaxScheme.Rcm, RecipientCategory.SpecifiedPersonRcm, PosRelation.InterState, GoodsCategory.General, GstTaxTreatment.ReverseCharge)]
    // Exempt because of what is carried, even though the tuple is otherwise taxable.
    [InlineData(GstServiceType.GtaRoadTransport, GtaTaxScheme.Fcm5NoItc, RecipientCategory.RegisteredBusiness, PosRelation.IntraState, GoodsCategory.AgriculturalProduce, GstTaxTreatment.Exempt)]
    [InlineData(GstServiceType.GtaRoadTransport, GtaTaxScheme.Fcm12WithItc, RecipientCategory.RegisteredBusiness, PosRelation.InterState, GoodsCategory.MilkSaltFoodgrain, GstTaxTreatment.Exempt)]
    // Not a GTA at all — no consignment note issued.
    [InlineData(GstServiceType.NonGtaRoadTransport, GtaTaxScheme.NotApplicable, RecipientCategory.RegisteredBusiness, PosRelation.IntraState, GoodsCategory.General, GstTaxTreatment.Exempt)]
    public async Task Each_booking_shape_resolves_to_exactly_one_seeded_rule(
        GstServiceType service, GtaTaxScheme scheme, RecipientCategory recipient,
        PosRelation pos, GoodsCategory goods, GstTaxTreatment expected)
    {
        using var db = NewDb();
        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: true, NullLogger.Instance);
        var repo = new GstRuleRepository(db);

        var isGta = service == GstServiceType.GtaRoadTransport;
        var rule = await repo.FindOneAsync(
            serviceType: service,
            providerIsGta: isGta,
            issuesConsignmentNote: isGta,
            providerGstRegistered: true,
            gtaTaxScheme: scheme,
            recipientCategory: recipient,
            posRelation: pos,
            onDate: OnDate,
            goodsCategory: goods,
            freightAmount: 25_000m);

        Assert.NotNull(rule);
        Assert.Equal(expected, rule!.TaxTreatment);
    }

    [Fact]
    public async Task Forward_charge_rules_split_into_the_correct_tax_legs()
    {
        using var db = NewDb();
        await GstRuleSeeder.EnsureRulesAsync(db, isDevelopment: true, NullLogger.Instance);

        foreach (var r in (await db.GstRules.ToListAsync())
                 .Where(r => r.TaxTreatment == GstTaxTreatment.ForwardCharge))
        {
            Assert.NotNull(r.GstRate);
            if (r.PosRelation == PosRelation.InterState)
            {
                // One IGST leg carrying the whole rate.
                Assert.Equal(r.GstRate, r.IgstRate);
                Assert.Null(r.CgstRate);
                Assert.Null(r.SgstRate);
            }
            else
            {
                // Split evenly between the centre and the state, summing to the headline rate.
                Assert.Null(r.IgstRate);
                Assert.Equal(r.GstRate, (r.CgstRate ?? 0m) + (r.SgstRate ?? 0m));
                Assert.Equal(r.CgstRate, r.SgstRate);
            }
        }
    }
}
