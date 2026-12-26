// Namespace deliberately NOT "KTransport.API.Options" — mirrors EWayBillOptions, so
// unqualified Options.Create(...) in KTransport.API.* code still binds the BCL
// Microsoft.Extensions.Options namespace.
namespace KTransport.API.Configuration;

/// <summary>
/// Config section: "Razorpay" in appsettings / env vars. Selects the adapter and holds
/// gateway credentials. All production secrets MUST come from env vars or user-secrets,
/// NEVER a checked-in appsettings.json. KeySecret and WebhookSecret are DISTINCT secrets
/// (ADR razorpay-subscription-billing §3) and are never serialized to any API response.
/// </summary>
public class RazorpayOptions
{
    public const string SectionName = "Razorpay";

    /// <summary>"Mock" (default, dev/CI — no live keys needed) or "Live".</summary>
    public string Adapter { get; set; } = "Mock";

    /// <summary>Razorpay public key id (rzp_live_… / rzp_test_…). Safe to expose to the browser.</summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>API key secret — used for API auth and the client-callback signature. SECRET.</summary>
    public string KeySecret { get; set; } = string.Empty;

    /// <summary>Webhook signing secret set in the Razorpay dashboard — used for X-Razorpay-Signature. SECRET and DISTINCT from <see cref="KeySecret"/>.</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    public string Currency { get; set; } = "INR";

    public int RequestTimeoutSeconds { get; set; } = 30;

    // ── Reconciliation (Phase 3) ──────────────────────────────────────────────
    // The background sweep that heals orders whose payment.captured webhook never arrived.

    /// <summary>How often the reconciliation sweep runs. Default 5 minutes.</summary>
    public int ReconcilePollSeconds { get; set; } = 300;

    /// <summary>A Created order is only polled once it is at least this old — gives the webhook its normal window first. Default 15 minutes.</summary>
    public int ReconcileMinAgeMinutes { get; set; } = 15;

    /// <summary>A still-unpaid Created order older than this is marked Expired (local lifecycle only). Default 24 hours.</summary>
    public int OrderExpiryHours { get; set; } = 24;

    public bool IsLive => string.Equals(Adapter, "Live", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The key the browser is allowed to open Razorpay Checkout with, or <c>null</c> when
    /// this environment has none.
    ///
    /// A checked-in placeholder is NOT a key. <see cref="KeyId"/> ships in appsettings.json
    /// as "DevOnlyRazorpayKeyIdNotARealCredential" so the options bind in dev and CI, and
    /// handing that to the browser is worse than handing it nothing: the checkout page reads
    /// a non-empty key as "a gateway is configured", loads Razorpay Checkout, and Razorpay
    /// rejects the credential — which the customer sees as Razorpay's own "Something went
    /// wrong" dialog on a page that never had any chance of taking a payment.
    ///
    /// Only a Live adapter holding a real key qualifies. Anything else returns null, which
    /// routes the page to the dev simulator or to an honest "not configured" message.
    /// </summary>
    public string? PublicKeyId =>
        IsLive
        && !string.IsNullOrWhiteSpace(KeyId)
        && !KeyId.StartsWith("DevOnly", System.StringComparison.OrdinalIgnoreCase)
            ? KeyId
            : null;
}
