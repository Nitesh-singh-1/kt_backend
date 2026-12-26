using System;
using System.Security.Cryptography;
using System.Text;

namespace KTransport.API.Services.Billing
{
    /// <summary>
    /// Razorpay HMAC-SHA256 signature primitives. Two DISTINCT checks (ADR §3):
    ///   • Webhook: HMAC(rawBody, WebhookSecret) == X-Razorpay-Signature.
    ///   • Client callback: HMAC("{orderId}|{paymentId}", KeySecret) == signature.
    /// Comparisons are constant-time. The webhook body MUST be the raw received bytes —
    /// never re-serialized JSON — so the caller reads the body as a string before parsing.
    /// </summary>
    public static class RazorpaySignature
    {
        /// <summary>Lowercase hex HMAC-SHA256 of <paramref name="payload"/> (UTF-8) keyed with <paramref name="secret"/>.</summary>
        public static string ComputeHex(string payload, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret ?? string.Empty));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload ?? string.Empty));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>Verify a webhook delivery. <paramml name="rawBody"/> is the exact received request body.</summary>
        public static bool VerifyWebhook(string rawBody, string? signatureHeader, string webhookSecret)
        {
            if (string.IsNullOrEmpty(signatureHeader) || string.IsNullOrEmpty(webhookSecret)) return false;
            var expected = ComputeHex(rawBody, webhookSecret);
            return FixedTimeEqualsHex(expected, signatureHeader);
        }

        /// <summary>Verify the browser client-callback signature (uses the API key secret, not the webhook secret).</summary>
        public static bool VerifyPaymentCallback(string orderId, string paymentId, string? signature, string keySecret)
        {
            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(keySecret)) return false;
            var expected = ComputeHex($"{orderId}|{paymentId}", keySecret);
            return FixedTimeEqualsHex(expected, signature);
        }

        private static bool FixedTimeEqualsHex(string expectedHex, string actualHex)
        {
            // Compare raw bytes in constant time; differing lengths are not equal.
            var a = Encoding.ASCII.GetBytes(expectedHex);
            var b = Encoding.ASCII.GetBytes(actualHex.Trim());
            if (a.Length != b.Length) return false;
            return CryptographicOperations.FixedTimeEquals(a, b);
        }
    }
}
