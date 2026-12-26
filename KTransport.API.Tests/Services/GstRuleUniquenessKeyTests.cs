using System.Linq;
using KTransport.API.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// gst_rules carries a unique index over the tuple that identifies a rule. When the two
/// exemption dimensions were added as columns, that index was left alone — so a goods-specific
/// rule and the general rule for the same tuple collided on insert, and the whole
/// narrower-rule-wins design could not actually be stored.
///
/// Nothing caught it: every other GST test runs on the in-memory provider, which does not
/// enforce indexes at all. It only surfaced when the application was started against Postgres
/// and the seeder failed with a 23505.
///
/// So this test asserts the shape of the EF *model* rather than database behaviour. It is the
/// one check that would have failed at the moment the columns were introduced, and it will fail
/// again for the next narrowing dimension someone adds without widening the key.
/// </summary>
public class GstRuleUniquenessKeyTests
{
    private static KTransportDbContext NewDb() =>
        new(new DbContextOptionsBuilder<KTransportDbContext>()
            .UseInMemoryDatabase("GstRuleIndexShape")
            .Options);

    [Theory]
    // The original categorical tuple.
    [InlineData("ServiceType")]
    [InlineData("ProviderIsGta")]
    [InlineData("IssuesConsignmentNote")]
    [InlineData("ProviderGstRegistered")]
    [InlineData("GtaTaxScheme")]
    [InlineData("RecipientCategory")]
    [InlineData("PosRelation")]
    [InlineData("EffectiveFrom")]
    // The narrowing dimensions. A rule that differs only by these is a DIFFERENT rule, and the
    // repository is built to hold both and prefer the narrower one.
    [InlineData("GoodsCategory")]
    [InlineData("MaxFreightAmount")]
    public void The_rule_uniqueness_key_includes(string propertyName)
    {
        using var db = NewDb();

        var index = db.Model.FindEntityType(typeof(KTransport.API.Models.Gst.GstRule))!
            .GetIndexes()
            .Single(i => i.GetDatabaseName() == "ix_gst_rules_tuple_effective");

        Assert.True(index.IsUnique);
        Assert.Contains(propertyName, index.Properties.Select(p => p.Name));
    }
}
