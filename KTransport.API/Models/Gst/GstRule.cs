using System;

namespace KTransport.API.Models.Gst;

/// <summary>
/// Versioned GST rule row. Global (not tenant-scoped) — platform-admin maintained.
/// A row referenced by any TaxCalculation is immutable except for EffectiveTo
/// and Active, enforced in GstRuleRepository.
/// </summary>
public class GstRule
{
    public Guid Id { get; set; }

    // Input tuple
    public GstServiceType ServiceType { get; set; }
    public bool ProviderIsGta { get; set; }
    public bool IssuesConsignmentNote { get; set; }
    public bool ProviderGstRegistered { get; set; }
    public GtaTaxScheme GtaTaxScheme { get; set; }
    public RecipientCategory RecipientCategory { get; set; }
    public PosRelation PosRelation { get; set; }

    // ── Optional narrowing dimensions ────────────────────────────────────────
    // Both are NULL on a general rule, which is why adding them changes nothing for the rules
    // already in the table. A row that sets either is MORE SPECIFIC and is preferred by
    // GstRuleRepository.FindOneAsync over the general row for the same input tuple.

    /// <summary>
    /// Restricts this rule to one kind of goods. NULL = applies whatever is being carried.
    /// Needed because GTA exemptions turn on what is in the truck (agricultural produce, milk,
    /// relief material and so on), which the tuple could not previously express.
    /// </summary>
    public GoodsCategory? GoodsCategory { get; set; }

    /// <summary>
    /// Upper freight bound, inclusive, in rupees. NULL = no ceiling. This is what lets a
    /// small-consignment threshold be expressed as data — e.g. "exempt at or below ₹X" — with
    /// its own effective window, so withdrawing such a threshold is just closing the row's
    /// EffectiveTo rather than changing code. A historical recalculation still replays the
    /// transaction date and therefore still sees the threshold that applied back then.
    /// </summary>
    public decimal? MaxFreightAmount { get; set; }

    // Resolved treatment
    public GstTaxTreatment TaxTreatment { get; set; }
    public decimal? GstRate { get; set; }
    public decimal? CgstRate { get; set; }
    public decimal? SgstRate { get; set; }
    public decimal? IgstRate { get; set; }
    public decimal? UtgstRate { get; set; }

    public bool ItcEligibleForProvider { get; set; }
    public string? RcmPayableBy { get; set; }
    public string? NotificationReference { get; set; }
    public string? ExceptionsNote { get; set; }

    // Validity window
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool Active { get; set; } = true;

    // Audit
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
