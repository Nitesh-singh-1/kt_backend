using KTransport.API.Configuration;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// Guards the one piece of Razorpay config that is deliberately sent to the browser.
///
/// Regression: appsettings.json ships KeyId as "DevOnlyRazorpayKeyIdNotARealCredential" so the
/// options bind in dev and CI. The checkout page reads a non-empty key as "a gateway is
/// configured", so emitting the placeholder made the page load Razorpay Checkout with a
/// credential Razorpay rejects — the customer saw Razorpay's own "Something went wrong" dialog
/// on a page that never had any chance of taking a payment. PublicKeyId must yield a key only
/// when a Live adapter holds a real one.
/// </summary>
public class RazorpayPublicKeyTests
{
    private static RazorpayOptions Options(string adapter, string keyId) =>
        new() { Adapter = adapter, KeyId = keyId };

    [Fact]
    public void Mock_adapter_never_exposes_a_key_even_when_one_is_configured()
    {
        // A developer with real test keys in user-secrets must still get the simulator,
        // not a half-live page, while the adapter says Mock.
        Assert.Null(Options("Mock", "rzp_test_realLookingKey").PublicKeyId);
    }

    [Fact]
    public void The_checked_in_placeholder_is_never_exposed()
    {
        Assert.Null(Options("Mock", "DevOnlyRazorpayKeyIdNotARealCredential").PublicKeyId);
        Assert.Null(Options("Live", "DevOnlyRazorpayKeyIdNotARealCredential").PublicKeyId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_keys_are_not_exposed(string keyId)
    {
        Assert.Null(Options("Live", keyId).PublicKeyId);
    }

    [Theory]
    [InlineData("rzp_test_abc123")]
    [InlineData("rzp_live_abc123")]
    public void A_live_adapter_with_a_real_key_exposes_it(string keyId)
    {
        Assert.Equal(keyId, Options("Live", keyId).PublicKeyId);
    }

    [Fact]
    public void Adapter_match_ignores_case()
    {
        Assert.Equal("rzp_live_x", Options("live", "rzp_live_x").PublicKeyId);
        Assert.Equal("rzp_live_x", Options("LIVE", "rzp_live_x").PublicKeyId);
    }

    [Fact]
    public void Default_options_expose_nothing()
    {
        Assert.Null(new RazorpayOptions().PublicKeyId);
    }
}
