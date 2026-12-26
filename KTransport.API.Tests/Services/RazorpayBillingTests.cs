using KTransport.API.Services.Billing;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// Money-critical unit tests for the Razorpay billing primitives (ADR razorpay-subscription-billing).
/// Covers the two distinct signature checks (webhook vs client-callback), tamper/length rejection,
/// and the rupee→paise conversion. DB-level idempotency (UNIQUE razorpay_payment_id / event_id) is a
/// Postgres guarantee not exercised by the InMemory provider — it is verified in the migration SQL.
/// </summary>
public class RazorpayBillingTests
{
    private const string WebhookSecret = "whsec_test_123";
    private const string KeySecret = "keysec_test_abc";

    [Fact]
    public void Webhook_signature_roundtrips_for_the_exact_raw_body()
    {
        var raw = "{\"event\":\"payment.captured\",\"payload\":{\"payment\":{\"entity\":{\"id\":\"pay_1\"}}}}";
        var sig = RazorpaySignature.ComputeHex(raw, WebhookSecret);

        Assert.True(RazorpaySignature.VerifyWebhook(raw, sig, WebhookSecret));
    }

    [Fact]
    public void Webhook_signature_rejects_a_tampered_body()
    {
        var raw = "{\"event\":\"payment.captured\",\"amount\":100}";
        var sig = RazorpaySignature.ComputeHex(raw, WebhookSecret);
        var tampered = "{\"event\":\"payment.captured\",\"amount\":999999}";

        Assert.False(RazorpaySignature.VerifyWebhook(tampered, sig, WebhookSecret));
    }

    [Fact]
    public void Webhook_signature_rejects_the_wrong_secret()
    {
        var raw = "{\"event\":\"payment.captured\"}";
        var sig = RazorpaySignature.ComputeHex(raw, WebhookSecret);

        Assert.False(RazorpaySignature.VerifyWebhook(raw, sig, "whsec_wrong"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("deadbeef")]        // wrong length
    [InlineData("not-hex-value")]   // garbage
    public void Webhook_signature_rejects_missing_or_malformed_headers(string? header)
    {
        var raw = "{\"event\":\"x\"}";
        Assert.False(RazorpaySignature.VerifyWebhook(raw, header, WebhookSecret));
    }

    [Fact]
    public void Client_callback_uses_order_pipe_payment_and_the_key_secret()
    {
        const string orderId = "order_abc";
        const string paymentId = "pay_xyz";
        var sig = RazorpaySignature.ComputeHex($"{orderId}|{paymentId}", KeySecret);

        Assert.True(RazorpaySignature.VerifyPaymentCallback(orderId, paymentId, sig, KeySecret));
        // The webhook secret must NOT validate a client callback (distinct secrets, ADR §3).
        Assert.False(RazorpaySignature.VerifyPaymentCallback(orderId, paymentId, sig, WebhookSecret));
    }

    [Fact]
    public void Client_callback_rejects_swapped_ids()
    {
        var sig = RazorpaySignature.ComputeHex("order_abc|pay_xyz", KeySecret);
        Assert.False(RazorpaySignature.VerifyPaymentCallback("pay_xyz", "order_abc", sig, KeySecret));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 100)]
    [InlineData(99.99, 9999)]
    [InlineData(1499.50, 149950)]
    [InlineData(0.005, 1)]   // half-up rounding
    public void ToPaise_converts_rupees_to_integer_paise(decimal rupees, long expectedPaise)
    {
        Assert.Equal(expectedPaise, BillingService.ToPaise(rupees));
    }

    // ── Phase 3 — refund amount handling ─────────────────────────────────────

    [Theory]
    [InlineData(1499.00, 149900)]
    [InlineData(500.50, 50050)]
    [InlineData(0.01, 1)]
    public void Partial_refund_amount_rounds_to_paise_for_the_gateway(decimal rupees, long expectedPaise)
    {
        // The refund path sends ToPaise(amount) to Razorpay — same rounding contract as checkout.
        Assert.Equal(expectedPaise, BillingService.ToPaise(rupees));
    }

    [Fact]
    public void Refund_full_minus_partial_leaves_the_exact_paise_balance()
    {
        // A ₹1499 capture, ₹500 already refunded ⇒ ₹999 refundable, with no paise drift.
        const decimal captured = 1499.00m;
        const decimal partial = 500.00m;
        var refundable = captured - partial;

        Assert.Equal(999.00m, refundable);
        Assert.Equal(99900, BillingService.ToPaise(refundable));
    }
}
