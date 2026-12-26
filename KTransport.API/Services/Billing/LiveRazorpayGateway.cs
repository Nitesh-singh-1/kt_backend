using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Configuration;
using Microsoft.Extensions.Options;

namespace KTransport.API.Services.Billing
{
    /// <summary>
    /// Live Razorpay API over the named "razorpay" HttpClient. Basic auth = KeyId:KeySecret.
    /// Pure HTTP, no SDK dependency (matches the EWayBill NIC adapter style).
    /// </summary>
    public class LiveRazorpayGateway : IRazorpayGateway
    {
        private const string ApiBase = "https://api.razorpay.com/v1";

        private readonly IHttpClientFactory _httpFactory;
        private readonly RazorpayOptions _options;

        public LiveRazorpayGateway(IHttpClientFactory httpFactory, IOptions<RazorpayOptions> options)
        {
            _httpFactory = httpFactory;
            _options = options.Value;
        }

        public async Task<GatewayOrder> CreateOrderAsync(
            long amountPaise,
            string currency,
            string receipt,
            IReadOnlyDictionary<string, string>? notes,
            CancellationToken ct = default)
        {
            using var req = NewRequest(HttpMethod.Post, $"{ApiBase}/orders");
            req.Content = JsonContent.Create(new
            {
                amount = amountPaise,
                currency,
                receipt,
                notes = notes ?? new Dictionary<string, string>(),
            });

            var body = await SendAsync(req, "order creation", ct);
            var order = JsonSerializer.Deserialize<RazorpayOrderResponse>(body)
                        ?? throw new InvalidOperationException("Razorpay returned an empty order response.");
            return new GatewayOrder(order.Id, order.Amount, order.Currency, order.Receipt ?? receipt, order.Status);
        }

        public async Task<IReadOnlyList<GatewayPayment>> FetchOrderPaymentsAsync(
            string razorpayOrderId,
            CancellationToken ct = default)
        {
            using var req = NewRequest(HttpMethod.Get, $"{ApiBase}/orders/{razorpayOrderId}/payments");
            var body = await SendAsync(req, "order payments fetch", ct);

            var coll = JsonSerializer.Deserialize<RazorpayPaymentCollection>(body);
            var list = new List<GatewayPayment>();
            foreach (var p in coll?.Items ?? new List<RazorpayPaymentResponse>())
            {
                DateTime? capturedAt = p.CreatedAt > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(p.CreatedAt).UtcDateTime
                    : null;
                list.Add(new GatewayPayment(p.Id, p.Amount, p.Currency, p.Status, p.Method, p.Fee, p.Tax, capturedAt));
            }
            return list;
        }

        public async Task<GatewayRefund> CreateRefundAsync(
            string razorpayPaymentId,
            long? amountPaise,
            IReadOnlyDictionary<string, string>? notes,
            CancellationToken ct = default)
        {
            using var req = NewRequest(HttpMethod.Post, $"{ApiBase}/payments/{razorpayPaymentId}/refund");
            // Razorpay: omit "amount" entirely for a full refund; include it (paise) for a partial.
            req.Content = amountPaise is { } paise
                ? JsonContent.Create(new { amount = paise, notes = notes ?? new Dictionary<string, string>() })
                : JsonContent.Create(new { notes = notes ?? new Dictionary<string, string>() });

            var body = await SendAsync(req, "refund creation", ct);
            var refund = JsonSerializer.Deserialize<RazorpayRefundResponse>(body)
                         ?? throw new InvalidOperationException("Razorpay returned an empty refund response.");
            return new GatewayRefund(refund.Id, refund.Amount, refund.Currency, refund.Status);
        }

        // ── HTTP plumbing ───────────────────────────────────────────────────────────

        private HttpRequestMessage NewRequest(HttpMethod method, string url)
        {
            var basic = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_options.KeyId}:{_options.KeySecret}"));
            var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
            return req;
        }

        private async Task<string> SendAsync(HttpRequestMessage req, string what, CancellationToken ct)
        {
            var client = _httpFactory.CreateClient("razorpay");
            client.Timeout = TimeSpan.FromSeconds(_options.RequestTimeoutSeconds);

            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Razorpay {what} failed ({(int)resp.StatusCode}): {body}");
            return body;
        }

        // ── Response shapes ──────────────────────────────────────────────────────────

        private sealed class RazorpayOrderResponse
        {
            [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
            [JsonPropertyName("amount")] public long Amount { get; set; }
            [JsonPropertyName("currency")] public string Currency { get; set; } = "INR";
            [JsonPropertyName("receipt")] public string? Receipt { get; set; }
            [JsonPropertyName("status")] public string Status { get; set; } = "created";
        }

        private sealed class RazorpayPaymentCollection
        {
            [JsonPropertyName("items")] public List<RazorpayPaymentResponse> Items { get; set; } = new();
        }

        private sealed class RazorpayPaymentResponse
        {
            [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
            [JsonPropertyName("amount")] public long Amount { get; set; }
            [JsonPropertyName("currency")] public string Currency { get; set; } = "INR";
            [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
            [JsonPropertyName("method")] public string? Method { get; set; }
            [JsonPropertyName("fee")] public long? Fee { get; set; }
            [JsonPropertyName("tax")] public long? Tax { get; set; }
            [JsonPropertyName("created_at")] public long CreatedAt { get; set; }
        }

        private sealed class RazorpayRefundResponse
        {
            [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
            [JsonPropertyName("amount")] public long Amount { get; set; }
            [JsonPropertyName("currency")] public string Currency { get; set; } = "INR";
            [JsonPropertyName("status")] public string Status { get; set; } = "pending";
        }
    }
}
