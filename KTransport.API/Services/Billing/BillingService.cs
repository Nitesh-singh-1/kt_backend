using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Configuration;
using KTransport.API.Data;
using KTransport.API.DTOs;
using KTransport.API.Models;
using KTransport.API.Models.Billing;
using KTransport.API.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KTransport.API.Services.Billing
{
    public class BillingService : IBillingService
    {
        private readonly KTransportDbContext _db;
        private readonly IRazorpayGateway _gateway;
        private readonly RazorpayOptions _options;
        private readonly ITenantContext _tenant;
        private readonly ILogger<BillingService> _logger;

        public BillingService(
            KTransportDbContext db,
            IRazorpayGateway gateway,
            IOptions<RazorpayOptions> options,
            ITenantContext tenant,
            ILogger<BillingService> logger)
        {
            _db = db;
            _gateway = gateway;
            _options = options.Value;
            _tenant = tenant;
            _logger = logger;
        }

        public async Task<(bool ok, string? error, CheckoutResponse? response)> CheckoutAsync(CheckoutRequest request, int? userId, CancellationToken ct = default)
        {
            if (!Enum.TryParse<OrderPurpose>(request.Purpose, ignoreCase: true, out var purpose))
                return (false, "Invalid purpose.", null);

            var tenantId = _tenant.CurrentTenantId;

            // SubscriptionPlan is global (not tenant-scoped).
            var plan = await _db.SubscriptionPlans.FirstOrDefaultAsync(p => p.Id == request.PlanId, ct);
            if (plan == null || !plan.IsActive)
                return (false, "Plan not found or inactive.", null);
            if (plan.MonthlyPrice <= 0m)
                return (false, "This plan has no payable price.", null);

            // The duration — and therefore the price — comes from an active cycle row, never from
            // anything the client sent. A client may ask for 12 months; it may not say what that
            // costs. Plans seeded before cycles existed fall back to MonthlyPrice x 1.
            var months = request.CycleMonths <= 0 ? 1 : request.CycleMonths;
            var cycle = await _db.SubscriptionPlanCycles
                .FirstOrDefaultAsync(c => c.SubscriptionPlanId == plan.Id && c.Months == months && c.IsActive, ct);

            decimal amount;
            if (cycle != null)
            {
                amount = cycle.Price;
            }
            else if (months == 1)
            {
                amount = plan.MonthlyPrice;
            }
            else
            {
                return (false, "That billing cycle isn't available for this plan.", null);
            }

            if (amount <= 0m)
                return (false, "This plan has no payable price.", null);

            // Reuse an existing open order for the same (tenant, plan, purpose, CYCLE) — avoids
            // duplicate gateway orders when the user reopens checkout. The cycle MUST be part of
            // the predicate: without it, someone who opens 1-month checkout, backs out, and
            // returns for 12 months would be handed the one-month order and granted a year for a
            // month's money.
            var existing = await _db.BillingOrders.IgnoreQueryFilters()
                .Where(o => o.TenantId == tenantId && o.TargetPlanId == plan.Id
                            && o.Purpose == purpose && o.CycleMonths == months
                            && o.Status == OrderStatus.Created)
                .OrderByDescending(o => o.Id)
                .FirstOrDefaultAsync(ct);

            if (existing != null)
                return (true, null, BuildCheckout(existing, plan));

            var amountPaise = ToPaise(amount);
            var receipt = $"sub{months}m_{DateTime.UtcNow:yyMMddHHmmss}_{Guid.NewGuid():N}".Substring(0, 38);

            GatewayOrder gatewayOrder;
            try
            {
                gatewayOrder = await _gateway.CreateOrderAsync(
                    amountPaise, _options.Currency, receipt,
                    new Dictionary<string, string>
                    {
                        ["tenant_id"] = tenantId.ToString(),
                        ["plan_id"] = plan.Id.ToString(),
                        ["purpose"] = purpose.ToString(),
                        ["cycle_months"] = months.ToString(),
                    }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Razorpay order creation failed for tenant {TenantId} plan {PlanId}.", tenantId, plan.Id);
                return (false, "Could not reach the payment gateway. Please try again.", null);
            }

            var order = new BillingOrder
            {
                TenantId = tenantId,
                RazorpayOrderId = gatewayOrder.Id,
                Purpose = purpose,
                TargetPlanId = plan.Id,
                CycleMonths = months,
                Amount = amount,
                Currency = _options.Currency,
                Receipt = receipt,
                Status = OrderStatus.Created,
                Notes = request.Notes,
                CreatedBy = userId,
                CreatedAt = DateTime.UtcNow,
            };
            _db.BillingOrders.Add(order);
            await _db.SaveChangesAsync(ct);

            return (true, null, BuildCheckout(order, plan));
        }

        public async Task<VerifyResponse> VerifyAsync(VerifyRequest request, CancellationToken ct = default)
        {
            var valid = RazorpaySignature.VerifyPaymentCallback(
                request.RazorpayOrderId, request.RazorpayPaymentId, request.RazorpaySignature, _options.KeySecret);

            if (!valid)
                return new VerifyResponse { Acknowledged = false, Message = "Signature verification failed." };

            var order = await _db.BillingOrders
                .FirstOrDefaultAsync(o => o.RazorpayOrderId == request.RazorpayOrderId, ct);

            return new VerifyResponse
            {
                Acknowledged = true,
                OrderStatus = order?.Status.ToString() ?? OrderStatus.Created.ToString(),
                Message = "Payment received; your subscription activates as soon as the gateway confirms it.",
            };
        }

        public async Task<SubscriptionStatusDto> GetSubscriptionAsync(CancellationToken ct = default)
        {
            var tenantId = _tenant.CurrentTenantId;

            var sub = await _db.TenantSubscriptions.IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId)
                .OrderByDescending(s => s.CreatedAt)
                .FirstOrDefaultAsync(ct);

            var plan = sub != null
                ? await _db.SubscriptionPlans.FirstOrDefaultAsync(p => p.Id == sub.SubscriptionPlanId, ct)
                : null;

            var lastPaymentAt = await _db.BillingPayments.IgnoreQueryFilters()
                .Where(p => p.TenantId == tenantId && p.Status == PaymentStatus.Captured)
                .OrderByDescending(p => p.CapturedAt)
                .Select(p => (DateTime?)p.CapturedAt)
                .FirstOrDefaultAsync(ct);

            return new SubscriptionStatusDto
            {
                PlanTier = plan?.Tier ?? "Starter",
                PlanName = plan?.Name ?? "Starter",
                Status = sub?.Status ?? "None",
                ExpiresAt = sub?.ExpiresAt,
                IsAutoRenew = sub?.IsAutoRenew ?? false,
                MonthlyPrice = plan?.MonthlyPrice ?? 0m,
                Currency = _options.Currency,
                LastPaymentAt = lastPaymentAt,
            };
        }

        /// <inheritdoc />
        public async Task<PaymentReceiptDto?> GetReceiptAsync(long orderId, CancellationToken ct = default)
        {
            var tenantId = _tenant.CurrentTenantId;

            var order = await _db.BillingOrders.IgnoreQueryFilters()
                .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == tenantId, ct);
            if (order == null) return null;

            // A receipt exists for money actually taken. An unpaid or failed order has none,
            // and issuing a document for one would assert a payment that never happened.
            var payment = await _db.BillingPayments.IgnoreQueryFilters()
                .Where(p => p.OrderId == order.Id && p.TenantId == tenantId && p.Status == PaymentStatus.Captured)
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync(ct);
            if (payment == null) return null;

            var plan = await _db.SubscriptionPlans.FirstOrDefaultAsync(p => p.Id == order.TargetPlanId, ct);
            var tenantName = await _db.Tenants.IgnoreQueryFilters()
                .Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(ct);

            // Refunding does not revoke access (ADR §6), so a refund is stated on the receipt
            // rather than voiding it: the document still records what was paid and for what.
            var refunds = await _db.BillingRefunds.IgnoreQueryFilters()
                .Where(r => r.PaymentId == payment.Id && r.Status == RefundStatus.Processed)
                .Select(r => r.Amount)
                .ToListAsync(ct);

            return new PaymentReceiptDto
            {
                ReceiptNo = BillingReceiptNumber.Build(payment.CapturedAt ?? payment.CreatedAt, payment.Id),
                IssuedAt = payment.CapturedAt ?? payment.CreatedAt,
                BuyerName = tenantName ?? string.Empty,
                PlanName = plan?.Name ?? string.Empty,
                PlanTier = plan?.Tier ?? string.Empty,
                CycleMonths = order.CycleMonths > 0 ? order.CycleMonths : 1,
                PeriodStart = payment.PeriodStart,
                PeriodEnd = payment.PeriodEnd,
                Amount = payment.Amount,
                Currency = payment.Currency,
                Method = payment.Method,
                PaidAt = payment.CapturedAt,
                RazorpayPaymentId = payment.RazorpayPaymentId,
                RazorpayOrderId = payment.RazorpayOrderId,
                OrderId = order.Id,
                Refunded = refunds.Count > 0,
                RefundedAmount = refunds.Sum(),
            };
        }

        public async Task<List<BillingOrderDto>> GetOrdersAsync(string? status, CancellationToken ct = default)
        {
            var tenantId = _tenant.CurrentTenantId;

            var q = _db.BillingOrders.IgnoreQueryFilters().Where(o => o.TenantId == tenantId);
            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var st))
                q = q.Where(o => o.Status == st);

            var orders = await q.OrderByDescending(o => o.Id).Take(200).ToListAsync(ct);
            var planNames = await _db.SubscriptionPlans
                .Where(p => orders.Select(o => o.TargetPlanId).Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

            // Paid-at = the captured payment for the order, if any.
            var orderIds = orders.Select(o => o.Id).ToList();
            var paidAt = await _db.BillingPayments.IgnoreQueryFilters()
                .Where(p => orderIds.Contains(p.OrderId) && p.Status == PaymentStatus.Captured)
                .GroupBy(p => p.OrderId)
                .Select(g => new { OrderId = g.Key, At = g.Max(x => x.CapturedAt) })
                .ToDictionaryAsync(x => x.OrderId, x => x.At, ct);

            return orders.Select(o => new BillingOrderDto
            {
                Id = o.Id,
                RazorpayOrderId = o.RazorpayOrderId,
                Purpose = o.Purpose.ToString(),
                PlanName = planNames.TryGetValue(o.TargetPlanId, out var n) ? n : string.Empty,
                Amount = o.Amount,
                Currency = o.Currency,
                Status = o.Status.ToString(),
                CreatedAt = o.CreatedAt,
                PaidAt = paidAt.TryGetValue(o.Id, out var at) ? at : null,
            }).ToList();
        }

        public async Task<(bool ok, string? error, RefundResponse? response)> RefundAsync(
            long orderId, decimal? amountRupees, string? reason, int? userId, CancellationToken ct = default)
        {
            // Platform-admin / cross-tenant: resolve by id, ignoring the tenant filter.
            var order = await _db.BillingOrders.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order == null)
                return (false, "Order not found.", null);
            if (order.Status != OrderStatus.Paid)
                return (false, "Only a paid order can be refunded.", null);

            var payment = await _db.BillingPayments.IgnoreQueryFilters()
                .Where(p => p.OrderId == order.Id && p.Status == PaymentStatus.Captured)
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync(ct);
            if (payment == null)
                return (false, "No captured payment found for this order.", null);

            // Refundable balance = captured amount minus refunds that are not Failed.
            var alreadyRefunded = await _db.BillingRefunds.IgnoreQueryFilters()
                .Where(r => r.PaymentId == payment.Id && r.Status != RefundStatus.Failed)
                .SumAsync(r => (decimal?)r.Amount, ct) ?? 0m;
            var refundable = payment.Amount - alreadyRefunded;
            if (refundable <= 0m)
                return (false, "This payment is already fully refunded.", null);

            var amount = amountRupees ?? refundable;
            if (amount <= 0m)
                return (false, "Refund amount must be positive.", null);
            if (amount > refundable)
                return (false, $"Refund exceeds the refundable balance ({refundable:0.00} {payment.Currency}).", null);

            GatewayRefund gw;
            try
            {
                gw = await _gateway.CreateRefundAsync(payment.RazorpayPaymentId, ToPaise(amount),
                    new Dictionary<string, string>
                    {
                        ["order_id"] = order.RazorpayOrderId,
                        ["reason"] = reason ?? string.Empty,
                    }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Razorpay refund failed for payment {PaymentId} (order {OrderId}).", payment.RazorpayPaymentId, order.Id);
                return (false, "Could not reach the payment gateway for the refund. No refund was created.", null);
            }

            var status = MapRefundStatus(gw.Status);

            // Idempotent on the refund id — a refund.* webhook may also try to insert this row.
            var existing = await _db.BillingRefunds.IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.RazorpayRefundId == gw.Id, ct);
            if (existing == null)
            {
                _db.BillingRefunds.Add(new BillingRefund
                {
                    TenantId = order.TenantId,
                    PaymentId = payment.Id,
                    RazorpayRefundId = gw.Id,
                    Amount = amount,
                    Currency = payment.Currency,
                    Status = status,
                    Reason = reason,
                    RazorpayEventId = null,
                    CreatedBy = userId,
                    CreatedAt = DateTime.UtcNow,
                });
                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // A concurrent webhook inserted the same refund id first — not an error.
                    _logger.LogInformation("Refund {RefundId} already recorded by a concurrent webhook.", gw.Id);
                }
            }

            _logger.LogWarning("Refund created: order {OrderId} payment {PaymentId} amount {Amount} {Currency} refund {RefundId} by user {UserId}.",
                order.Id, payment.Id, amount, payment.Currency, gw.Id, userId);

            return (true, null, new RefundResponse
            {
                OrderId = order.Id,
                PaymentId = payment.Id,
                RazorpayRefundId = gw.Id,
                Amount = amount,
                Currency = payment.Currency,
                Status = status.ToString(),
            });
        }

        private static RefundStatus MapRefundStatus(string? gatewayStatus) => gatewayStatus?.ToLowerInvariant() switch
        {
            "processed" => RefundStatus.Processed,
            "failed" => RefundStatus.Failed,
            _ => RefundStatus.Pending,
        };

        public async Task<List<BillingPlanDto>> GetPlansAsync(CancellationToken ct = default)
        {
            var tenantId = _tenant.CurrentTenantId;

            var currentPlanId = await _db.TenantSubscriptions.IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId)
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => (Guid?)s.SubscriptionPlanId)
                .FirstOrDefaultAsync(ct);

            // SubscriptionPlans are global (not tenant-scoped). Only payable, active plans are purchasable.
            var plans = await _db.SubscriptionPlans
                .Where(p => p.IsActive && p.MonthlyPrice > 0m)
                .OrderBy(p => p.MonthlyPrice)
                .ToListAsync(ct);

            var cycles = await LoadCyclesAsync(plans.Select(p => p.Id).ToList(), ct);

            return plans.Select(p => new BillingPlanDto
            {
                Id = p.Id,
                Name = p.Name,
                Tier = p.Tier,
                MonthlyPrice = p.MonthlyPrice,
                Currency = _options.Currency,
                IsCurrent = currentPlanId.HasValue && currentPlanId.Value == p.Id,
                Cycles = BuildCycles(p, cycles),
            }).ToList();
        }

        /// <summary>
        /// Anonymous pricing-page variant of <see cref="GetPlansAsync"/>. Reads only the global
        /// SubscriptionPlans table — no tenant context is touched, so this is safe without a JWT.
        /// </summary>
        public async Task<List<BillingPlanDto>> GetPublicPlansAsync(CancellationToken ct = default)
        {
            var plans = await _db.SubscriptionPlans
                .Where(p => p.IsActive && p.MonthlyPrice > 0m)
                .OrderBy(p => p.MonthlyPrice)
                .ToListAsync(ct);

            var cycles = await LoadCyclesAsync(plans.Select(p => p.Id).ToList(), ct);

            return plans.Select(p => new BillingPlanDto
            {
                Id = p.Id,
                Name = p.Name,
                Tier = p.Tier,
                MonthlyPrice = p.MonthlyPrice,
                Currency = _options.Currency,
                IsCurrent = false, // no signed-in tenant to compare against
                Cycles = BuildCycles(p, cycles),
            }).ToList();
        }

        private async Task<List<SubscriptionPlanCycle>> LoadCyclesAsync(List<Guid> planIds, CancellationToken ct) =>
            planIds.Count == 0
                ? new List<SubscriptionPlanCycle>()
                : await _db.SubscriptionPlanCycles
                    .Where(c => planIds.Contains(c.SubscriptionPlanId) && c.IsActive)
                    .OrderBy(c => c.DisplayOrder).ThenBy(c => c.Months)
                    .ToListAsync(ct);

        /// <summary>
        /// Project a plan's purchasable durations. Savings are computed here against the plan's
        /// MonthlyPrice rather than read from a column, so the badge can never disagree with the
        /// price we actually charge. A plan with no cycle rows still offers its monthly price, so
        /// the picker is never empty.
        /// </summary>
        public static List<BillingPlanCycleDto> BuildCycles(SubscriptionPlan plan, List<SubscriptionPlanCycle> all)
        {
            var mine = all.Where(c => c.SubscriptionPlanId == plan.Id).ToList();
            if (mine.Count == 0)
            {
                return new List<BillingPlanCycleDto>
                {
                    new() { Months = 1, Price = plan.MonthlyPrice, PricePerMonth = plan.MonthlyPrice },
                };
            }

            return mine.Select(c =>
            {
                var undiscounted = plan.MonthlyPrice * c.Months;
                var savings = undiscounted - c.Price;
                return new BillingPlanCycleDto
                {
                    Months = c.Months,
                    Price = c.Price,
                    PricePerMonth = Math.Round(c.Price / c.Months, 2, MidpointRounding.AwayFromZero),
                    Savings = savings > 0m ? savings : 0m,
                    SavingsPercent = undiscounted > 0m && savings > 0m
                        ? (int)Math.Round(savings / undiscounted * 100m, MidpointRounding.AwayFromZero)
                        : 0,
                };
            }).ToList();
        }

        private CheckoutResponse BuildCheckout(BillingOrder order, SubscriptionPlan plan) => new()
        {
            BillingOrderId = order.Id,
            RazorpayOrderId = order.RazorpayOrderId,
            // Never the raw KeyId: a placeholder would put the page into gateway mode
            // and open Razorpay Checkout with a credential it rejects. See RazorpayOptions.PublicKeyId.
            KeyId = _options.PublicKeyId,
            Amount = ToPaise(order.Amount),
            Currency = order.Currency,
            Receipt = order.Receipt,
            PlanName = plan.Name,
            CycleMonths = order.CycleMonths,
        };

        /// <summary>Rupees → paise (Razorpay smallest unit), half-up rounded to an integer.</summary>
        public static long ToPaise(decimal rupees) => (long)Math.Round(rupees * 100m, MidpointRounding.AwayFromZero);
    }
}
