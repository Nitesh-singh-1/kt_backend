using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Configuration;
using KTransport.API.Data;
using KTransport.API.Models.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KTransport.API.Services.Billing
{
    /// <summary>
    /// Phase 3 reconciliation sweep (ADR razorpay-subscription-billing §6). A hosted
    /// <see cref="BackgroundService"/> that heals the webhook's failure modes: it scans
    /// <c>billing_orders</c> still in <see cref="OrderStatus.Created"/> past their grace window and
    /// asks Razorpay directly whether a payment was captured.
    ///   • captured at the gateway → <see cref="IBillingWebhookService.ReconcileCapturedAsync"/> runs
    ///     the SAME exactly-once grant core as the webhook (idempotent on razorpay_payment_id, so it
    ///     races a late webhook safely — never a double grant);
    ///   • still unpaid past <see cref="RazorpayOptions.OrderExpiryHours"/> → marked
    ///     <see cref="OrderStatus.Expired"/> (local lifecycle only, so it stops being polled).
    /// Runs OUTSIDE any HTTP request, so it bypasses the tenant query filter and pins the tenant per
    /// order via <see cref="ITenantContext"/>, exactly like <c>AutoPostingDispatcher</c>.
    /// </summary>
    public class BillingReconciliationService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly RazorpayOptions _options;
        private readonly ILogger<BillingReconciliationService> _logger;

        private const int MaxOrdersPerPass = 200;

        public BillingReconciliationService(
            IServiceScopeFactory scopeFactory,
            IOptions<RazorpayOptions> options,
            ILogger<BillingReconciliationService> logger)
        {
            _scopeFactory = scopeFactory;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Let migrations/seeding finish before the first sweep.
            try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); }
            catch (OperationCanceledException) { return; }

            var interval = TimeSpan.FromSeconds(Math.Max(30, _options.ReconcilePollSeconds));

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await SweepAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Billing reconciliation pass failed; will retry next interval.");
                }

                try { await Task.Delay(interval, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }

        private async Task SweepAsync(CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var olderThan = now.AddMinutes(-Math.Max(1, _options.ReconcileMinAgeMinutes));
            var expireBefore = now.AddHours(-Math.Max(1, _options.OrderExpiryHours));

            // Snapshot the stale orders first (short-lived scope), then process each in its own scope.
            StaleOrder[] stale;
            using (var scanScope = _scopeFactory.CreateScope())
            {
                var db = scanScope.ServiceProvider.GetRequiredService<KTransportDbContext>();
                stale = await db.BillingOrders
                    .IgnoreQueryFilters()
                    .Where(o => o.Status == OrderStatus.Created && o.CreatedAt <= olderThan)
                    .OrderBy(o => o.CreatedAt)
                    .Take(MaxOrdersPerPass)
                    .Select(o => new StaleOrder { Id = o.Id, RazorpayOrderId = o.RazorpayOrderId, CreatedAt = o.CreatedAt })
                    .ToArrayAsync(ct);
            }

            if (stale.Length == 0) return;
            _logger.LogInformation("Billing reconciliation: {Count} stale Created order(s) to check.", stale.Length);

            foreach (var order in stale)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await ReconcileOneAsync(order.Id, order.RazorpayOrderId, order.CreatedAt <= expireBefore, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Reconciliation failed for order {OrderId} ({RzpOrderId}).", order.Id, order.RazorpayOrderId);
                }
            }
        }

        private async Task ReconcileOneAsync(long orderId, string razorpayOrderId, bool pastExpiry, CancellationToken ct)
        {
            using var scope = _scopeFactory.CreateScope();
            var gateway = scope.ServiceProvider.GetRequiredService<IRazorpayGateway>();
            var webhook = scope.ServiceProvider.GetRequiredService<IBillingWebhookService>();

            var payments = await gateway.FetchOrderPaymentsAsync(razorpayOrderId, ct);
            var captured = payments.FirstOrDefault(p => string.Equals(p.Status, "captured", StringComparison.OrdinalIgnoreCase));

            if (captured != null)
            {
                var healed = await webhook.ReconcileCapturedAsync(orderId, captured, ct);
                if (healed)
                    _logger.LogWarning("Reconciliation HEALED a missed capture: order {OrderId} payment {PaymentId}.", orderId, captured.Id);
                return;
            }

            // No captured payment and past the expiry window → close the local intent so we stop polling it.
            if (pastExpiry)
            {
                var db = scope.ServiceProvider.GetRequiredService<KTransportDbContext>();
                var row = await db.BillingOrders.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == orderId, ct);
                if (row != null && row.Status == OrderStatus.Created)
                {
                    row.Status = OrderStatus.Expired;
                    row.UpdatedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync(ct);
                    _logger.LogInformation("Reconciliation expired unpaid order {OrderId} ({RzpOrderId}).", orderId, razorpayOrderId);
                }
            }
        }

        private sealed class StaleOrder
        {
            public long Id { get; set; }
            public string RazorpayOrderId { get; set; } = string.Empty;
            public DateTime CreatedAt { get; set; }
        }
    }
}
