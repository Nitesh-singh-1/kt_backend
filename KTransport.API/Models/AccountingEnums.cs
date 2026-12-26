using System.Text.Json.Serialization;

namespace KTransport.API.Models
{
    // Every enum here carries [JsonStringEnumConverter], matching the convention set by
    // Models/Gst/GstEnums.cs, so the wire format is the readable name on the way in as well
    // as out.
    //
    // Without it the API was asymmetric and quietly so: responses carry strings — the DTOs
    // declare AccountType, DrCr and the rest as string — while requests bind the enum itself,
    // and System.Text.Json accepts only integers for an enum by default. A client that echoed
    // back the "DR" it had just been given got a 400. The converter also still accepts the
    // integers, so nothing that already sends them breaks.

    /// <summary>Top-level classification of a ledger account (drives P&L vs Balance-Sheet placement).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum AccountType
    {
        Asset,
        Liability,
        Equity,
        Income,
        Expense
    }

    /// <summary>The side an amount sits on. Stored as the two-letter "DR"/"CR" via HasConversion&lt;string&gt;().</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum DrCr
    {
        DR,
        CR
    }

    /// <summary>The eight Tally accounting voucher types (ADR accounting-ledger-architecture.md §1).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum VoucherType
    {
        Contra,
        Payment,
        Receipt,
        Journal,
        Sales,
        Purchase,
        CreditNote,
        DebitNote
    }

    /// <summary>Lifecycle of a voucher. Posted is immutable; a correction is a Reversed mirror.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum VoucherStatus
    {
        Draft,
        Posted,
        Reversed
    }

    /// <summary>A financial year is Open (postable) or Closed (back-dated posting rejected).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum PeriodStatus
    {
        Open,
        Closed
    }
}
