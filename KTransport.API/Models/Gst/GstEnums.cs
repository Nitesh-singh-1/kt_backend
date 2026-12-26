using System.Text.Json.Serialization;

namespace KTransport.API.Models.Gst;

// All GST enums carry [JsonStringEnumConverter] so API wire format uses the
// name strings ("NotApplicable", "Fcm5NoItc", …) matching the OpenAPI contract
// in .agent/contracts/TASK-033-gst-registration.yaml. Without this, the
// default System.Text.Json serializer reads/writes them as integers and
// requests like {"gtaTaxScheme":"NotApplicable"} fail with a 400.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GstServiceType
{
    GtaRoadTransport = 1,
    NonGtaRoadTransport = 2,
    OwnGoodsMovement = 3,
    Other = 99
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GtaTaxScheme
{
    NotApplicable = 0,
    Fcm5NoItc = 1,
    Fcm12WithItc = 2,
    Rcm = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecipientCategory
{
    RegisteredBusiness = 1,
    UnregisteredBusiness = 2,
    Government = 3,
    Individual = 4,
    SpecifiedPersonRcm = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PosRelation
{
    IntraState = 1,
    InterState = 2,
    UnionTerritory = 3,
    Export = 4,
    Import = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GstTaxTreatment
{
    ForwardCharge = 1,
    ReverseCharge = 2,
    Exempt = 3,
    OutOfScope = 4
}

/// <summary>
/// What is being carried, to the level of detail GST actually cares about.
///
/// GTA exemptions turn on the NATURE of the goods, not just on who is paying whom — so without
/// this dimension the rule table cannot express them at all and every consignment resolves to a
/// taxable rule. <see cref="General"/> is the catch-all; the rest are the categories that appear
/// in the exemption entries for transport of goods by road.
///
/// A <see cref="GstRule"/> leaves its category NULL to mean "any goods"; a row that names a
/// category is more specific and wins over the general row (see GstRuleRepository.FindOneAsync).
/// Which categories are actually exempt, and from when, is DATA — rows in gst_rules with their
/// own effective dates and notification reference — never logic in the engine.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GoodsCategory
{
    General = 0,
    AgriculturalProduce = 1,
    MilkSaltFoodgrain = 2,
    OrganicManure = 3,
    NewspaperOrMagazine = 4,
    ReliefMaterial = 5,
    DefenceEquipment = 6,
    /// <summary>Registered-brand / packaged goods, called out separately because several
    /// exemption entries explicitly exclude them.</summary>
    BrandedPackaged = 7
}
