using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Common;
using KTransport.API.Configuration;
using KTransport.API.Data;
using KTransport.API.Models;
using KTransport.API.Models.Billing;
using KTransport.API.Services.Rbac;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KTransport.API.Services.Billing
{
    public class BillingWebhookService : IBillingWebhookService
    {
        private const string Provider = "razorpay";
        private const string PgUniqueViolation = "23505";

        private readonly KTransportDbContext _db;
        private readonly RazorpayOptions _options;
        private readonly ITenantContext _tenant;
        private readonly ILogger<BillingWebhookService> _logger;

        public BillingWebhookService(
            KTransportDbContext db,
            IOptions<RazorpayOptions> options,
            ITenantContext tenant,
            ILogger<BillingWebhookService> logger)
        {
            _db = db;
            _options = options.Value;
            _tenant = tenant;
            _logger = logger;
        }

        public async Task<WebhookIngestResult> IngestAsync(
            string rawBody,
            string? signatureHeader,
            string? eventIdHeader,
            CancellationToken ct = default)
        {
            // 1. Verify the signature on the RAW body BEFORE parsing (ADR §3).
            if (!RazorpaySignature.VerifyWebhook(rawBody, signatureHeader, _options.WebhookSecret))
            {
                _logger.LogWarning("Razorpay webhook signature verification failed (event_id header: {EventId}).", eventIdHeader);
                await TryRecordIgnoredAsync(eventIdHeader, rawBody, "signature_verification_failed", ct);
                return WebhookIngestResult.SignatureInvalid;
            }

            // 2. Parse the verified body.
            var evt = ParsePayload(rawBody);
            var eventId = !string.IsNullOrWhiteSpace(eventIdHeader) ? eventIdHeader!.Trim() : DeterministicFallbackId(rawBody);

            // 3. Fast duplicate short-circuit (the UNIQUE(provider,event_id) is the real guard).
            var existing = await _db.WebhookEvents
                .FirstOrDefaultAsync(e => e.Provider == Provider && e.EventId == eventId, ct);
            if (existing is { ProcessingStatus: WebhookProcessingStatus.Processed or WebhookProcessingStatus.Ignored })
                return WebhookIngestResult.Duplicate;

            // 4. Process atomically: event row + payment row + grant in ONE transaction, so a retry
            //    either sees the finished result (step 3) or redoes the whole thing cleanly. The money
            //    effect is additionally unique-keyed on billing_payments.razorpay_payment_id.
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var row = existing ?? new WebhookEvent
                {
                    Provider = Provider,
                    EventId = eventId,
                    EventType = evt.EventType ?? "unknown",
                    SignatureVerified = true,
                    ProcessingStatus = WebhookProcessingStatus.Received,
                    RazorpayPaymentId = evt.PaymentId,
                    RazorpayOrderId = evt.OrderId,
                    PayloadJson = rawBody,
                    ReceivedAt = DateTime.UtcNow,
                };
                if (existing == null)
                {
                    _db.WebhookEvents.Add(row);
                    await _db.SaveChangesAsync(ct); // claims the unique event id
                }

                // Resolve the tenant from the referenced order (cross-tenant read: webhook is anonymous).
                BillingOrder? order = null;
                if (!string.IsNullOrEmpty(evt.OrderId))
                {
                    order = await _db.BillingOrders.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(o => o.RazorpayOrderId == evt.OrderId, ct);
                }

                if (order == null)
                {
                    row.ProcessingStatus = WebhookProcessingStatus.Ignored;
                    row.Error = "order_not_found";
                    row.ProcessedAt = DateTime.UtcNow;
                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    return WebhookIngestResult.Processed;
                }

                // Pin the tenant so scoped reads/writes resolve correctly for the rest of this request.
                _tenant.SetTenantId(order.TenantId);
                row.TenantId = order.TenantId;

                switch (evt.EventType)
                {
                    case "payment.captured":
                        await ApplyCapturedAsync(order, evt, eventId, ct);
                        row.ProcessingStatus = WebhookProcessingStatus.Processed;
                        break;
                    case "payment.failed":
                        await ApplyFailedAsync(order, evt, eventId, ct);
                        row.ProcessingStatus = WebhookProcessingStatus.Processed;
                        break;
                    case "refund.created":
                    case "refund.processed":
                    case "refund.failed":
                        await ApplyRefundAsync(order, evt, eventId, ct);
                        row.ProcessingStatus = WebhookProcessingStatus.Processed;
                        break;
                    case "order.paid":
                        // Lifecycle echo of payment.captured — the capture event drives the grant.
                        row.ProcessingStatus = WebhookProcessingStatus.Processed;
                        break;
                    default:
                        row.ProcessingStatus = WebhookProcessingStatus.Ignored;
                        row.Error = "unhandled_event_type";
                        break;
                }

                row.ProcessedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return WebhookIngestResult.Processed;
            }
            catch (DbUpdateException ex) when (IsIdempotencyRace(ex))
            {
                // Concurrent redelivery claimed the event id (or the payment id) first — safe no-op.
                await tx.RollbackAsync(ct);
                _logger.LogInformation("Razorpay webhook {EventId} lost a concurrent insert race; treating as duplicate.", eventId);
                return WebhookIngestResult.Duplicate;
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(ct);
                _logger.LogError(ex, "Razorpay webhook {EventId} processing failed; asking for retry.", eventId);
                await TryMarkFailedAsync(eventId, evt, rawBody, ex.Message, ct);
                return WebhookIngestResult.Error;
            }
        }

        // ── Money effects ──────────────────────────────────────────────────────────

        private Task ApplyCapturedAsync(BillingOrder order, RzpEvent evt, string eventId, CancellationToken ct)
            => RecordCapturedAndGrantAsync(
                order,
                paymentId: evt.PaymentId ?? string.Empty,
                amount: FromPaise(evt.AmountPaise) ?? order.Amount,
                currency: evt.Currency ?? order.Currency,
                method: evt.Method,
                fee: FromPaise(evt.FeePaise),
                tax: FromPaise(evt.TaxPaise),
                eventId: eventId,
                capturedAt: evt.CreatedAt ?? DateTime.UtcNow,
                ct);

        /// <summary>
        /// The single money core shared by the webhook (<see cref="ApplyCapturedAsync"/>) and
        /// reconciliation (<see cref="ReconcileCapturedAsync"/>): insert the captured payment
        /// (idempotent on razorpay_payment_id) and, only on a FRESH insert, extend the subscription.
        /// The UNIQUE constraint on billing_payments makes the grant exactly-once, so whichever of the
        /// two paths inserts the payment row first wins and the other no-ops.
        /// </summary>
        private async Task RecordCapturedAndGrantAsync(
            BillingOrder order, string paymentId, decimal amount, string currency,
            string? method, decimal? fee, decimal? tax, string eventId, DateTime capturedAt, CancellationToken ct)
        {
            var alreadyRecorded = await _db.BillingPayments.IgnoreQueryFilters()
                .AnyAsync(p => p.RazorpayPaymentId == paymentId, ct);
            if (alreadyRecorded)
            {
                if (order.Status != OrderStatus.Paid) { order.Status = OrderStatus.Paid; order.UpdatedAt = DateTime.UtcNow; }
                return; // grant already applied on first processing
            }

            var payment = new BillingPayment
            {
                TenantId = order.TenantId,
                OrderId = order.Id,
                RazorpayPaymentId = paymentId,
                RazorpayOrderId = order.RazorpayOrderId,
                Amount = amount,
                Currency = currency,
                Status = PaymentStatus.Captured,
                Method = method,
                Fee = fee,
                Tax = tax,
                RazorpayEventId = eventId,
                CapturedAt = capturedAt,
                CreatedAt = DateTime.UtcNow,
            };
            _db.BillingPayments.Add(payment);
            order.Status = OrderStatus.Paid;
            order.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            // The grant stamps the window it produced onto this payment, inside the same
            // transaction, so a receipt can state the period without reconstructing it.
            await GrantEntitlementAsync(order, payment, ct);
        }

        /// <summary>
        /// Reconciliation heal (ADR §6): a sweep found a captured gateway payment whose webhook never
        /// arrived. Runs the same exactly-once money core inside its own transaction, writing a
        /// <c>recon:{paymentId}</c> audit row on <c>webhook_events</c> (SignatureVerified = false). If the
        /// real webhook is racing us, one side loses the UNIQUE insert and no-ops — never a double grant.
        /// </summary>
        public async Task<bool> ReconcileCapturedAsync(long billingOrderId, GatewayPayment payment, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(payment.Id)) return false;

            // Fast exit if the webhook (or a previous sweep) already recorded this payment.
            if (await _db.BillingPayments.IgnoreQueryFilters().AnyAsync(p => p.RazorpayPaymentId == payment.Id, ct))
                return false;

            var eventId = "recon:" + payment.Id;
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var evtRow = await _db.WebhookEvents
                    .FirstOrDefaultAsync(e => e.Provider == Provider && e.EventId == eventId, ct);
                if (evtRow == null)
                {
                    evtRow = new WebhookEvent
                    {
                        Provider = Provider,
                        EventId = eventId,
                        EventType = "payment.captured.reconciled",
                        SignatureVerified = false,
                        ProcessingStatus = WebhookProcessingStatus.Received,
                        RazorpayPaymentId = payment.Id,
                        PayloadJson = string.Empty,
                        ReceivedAt = DateTime.UtcNow,
                    };
                    _db.WebhookEvents.Add(evtRow);
                    await _db.SaveChangesAsync(ct); // claims recon:{paymentId}
                }
                else if (evtRow.ProcessingStatus == WebhookProcessingStatus.Processed)
                {
                    await tx.RollbackAsync(ct);
                    return false; // a prior sweep already healed it
                }

                var order = await _db.BillingOrders.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(o => o.Id == billingOrderId, ct);
                if (order == null)
                {
                    evtRow.ProcessingStatus = WebhookProcessingStatus.Ignored;
                    evtRow.Error = "order_not_found";
                    evtRow.ProcessedAt = DateTime.UtcNow;
                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    return false;
                }

                _tenant.SetTenantId(order.TenantId);
                evtRow.TenantId = order.TenantId;
                evtRow.RazorpayOrderId = order.RazorpayOrderId;

                await RecordCapturedAndGrantAsync(
                    order,
                    paymentId: payment.Id,
                    amount: FromPaise(payment.AmountPaise) ?? order.Amount,
                    currency: payment.Currency ?? order.Currency,
                    method: payment.Method,
                    fee: FromPaise(payment.FeePaise),
                    tax: FromPaise(payment.TaxPaise),
                    eventId: eventId,
                    capturedAt: payment.CapturedAt ?? DateTime.UtcNow,
                    ct);

                evtRow.ProcessingStatus = WebhookProcessingStatus.Processed;
                evtRow.ProcessedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return true;
            }
            catch (DbUpdateException ex) when (IsIdempotencyRace(ex))
            {
                // The real webhook (or a concurrent sweep) claimed the payment/recon id first — safe no-op.
                await tx.RollbackAsync(ct);
                _logger.LogInformation("Reconciliation for payment {PaymentId} lost a race with the webhook; no-op.", payment.Id);
                return false;
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(ct);
                _logger.LogError(ex, "Reconciliation heal failed for order {OrderId} payment {PaymentId}.", billingOrderId, payment.Id);
                throw; // let the sweep log and retry next pass
            }
        }

        private async Task ApplyFailedAsync(BillingOrder order, RzpEvent evt, string eventId, CancellationToken ct)
        {
            var alreadyRecorded = !string.IsNullOrEmpty(evt.PaymentId)
                && await _db.BillingPayments.IgnoreQueryFilters().AnyAsync(p => p.RazorpayPaymentId == evt.PaymentId, ct);
            if (!alreadyRecorded)
            {
                _db.BillingPayments.Add(new BillingPayment
                {
                    TenantId = order.TenantId,
                    OrderId = order.Id,
                    RazorpayPaymentId = evt.PaymentId ?? $"failed_{eventId}",
                    RazorpayOrderId = order.RazorpayOrderId,
                    Amount = FromPaise(evt.AmountPaise) ?? order.Amount,
                    Currency = evt.Currency ?? order.Currency,
                    Status = PaymentStatus.Failed,
                    Method = evt.Method,
                    RazorpayEventId = eventId,
                    CreatedAt = DateTime.UtcNow,
                });
            }
            // A failed attempt never flips a Paid order back; only an unpaid order is marked Failed.
            if (order.Status == OrderStatus.Created) { order.Status = OrderStatus.Failed; order.UpdatedAt = DateTime.UtcNow; }
            await _db.SaveChangesAsync(ct);
        }

        /// <summary>
        /// Record/advance a refund (keyed on razorpay_refund_id). A refund NEVER rewrites the payment
        /// ledger (DB Rule 4) — it is this separate <see cref="BillingRefund"/> row, whose own status
        /// progresses Pending → Processed/Failed. Refunding money does NOT revoke entitlement; access is
        /// a separate platform-admin action (ADR §6). Covers both our own API-initiated refunds (row
        /// already present → status advance) and dashboard-initiated ones (insert).
        /// </summary>
        private async Task ApplyRefundAsync(BillingOrder order, RzpEvent evt, string eventId, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(evt.RefundId)) return; // nothing to key on

            var status = evt.EventType switch
            {
                "refund.processed" => RefundStatus.Processed,
                "refund.failed" => RefundStatus.Failed,
                _ => RefundStatus.Pending,
            };

            var existing = await _db.BillingRefunds.IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.RazorpayRefundId == evt.RefundId, ct);
            if (existing != null)
            {
                existing.Status = status;             // own lifecycle progression, not a ledger rewrite
                existing.RazorpayEventId = eventId;
                await _db.SaveChangesAsync(ct);
                return;
            }

            // Dashboard-initiated refund we have not seen: locate the payment it reverses (required FK).
            var payment = string.IsNullOrEmpty(evt.PaymentId)
                ? null
                : await _db.BillingPayments.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.RazorpayPaymentId == evt.PaymentId, ct);
            if (payment == null)
            {
                _logger.LogWarning("Refund {RefundId} references unknown payment {PaymentId}; recorded as event only.", evt.RefundId, evt.PaymentId);
                return;
            }

            _db.BillingRefunds.Add(new BillingRefund
            {
                TenantId = order.TenantId,
                PaymentId = payment.Id,
                RazorpayRefundId = evt.RefundId,
                Amount = FromPaise(evt.RefundAmountPaise) ?? 0m,
                Currency = evt.Currency ?? order.Currency,
                Status = status,
                RazorpayEventId = eventId,
                CreatedAt = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync(ct);
        }

        /// <summary>
        /// Extend/activate the tenant's subscription by the cycle the ORDER bought, and ensure the
        /// plan's modules are enabled. The duration is read off the order, never from current
        /// pricing, so re-pricing a cycle can never change what an already-paid order granted.
        /// </summary>
        private async Task GrantEntitlementAsync(BillingOrder order, BillingPayment? payment, CancellationToken ct)
        {
            var plan = await _db.SubscriptionPlans.FirstOrDefaultAsync(p => p.Id == order.TargetPlanId, ct);
            if (plan == null)
            {
                _logger.LogError("Billing grant: plan {PlanId} missing for order {OrderId}.", order.TargetPlanId, order.Id);
                return;
            }

            var now = DateTime.UtcNow;
            var sub = await _db.TenantSubscriptions.IgnoreQueryFilters()
                .Where(s => s.TenantId == order.TenantId)
                .OrderByDescending(s => s.CreatedAt)
                .FirstOrDefaultAsync(ct);

            var baseDate = (sub?.ExpiresAt is { } exp && exp > now) ? exp : now;
            // Orders placed before multi-month cycles existed have cycle_months defaulted to 1, so
            // this stays correct for every historical row without a backfill.
            var months = order.CycleMonths > 0 ? order.CycleMonths : 1;
            var newExpiry = baseDate.AddMonths(months);

            if (payment != null)
            {
                payment.PeriodStart = baseDate;
                payment.PeriodEnd = newExpiry;
            }

            if (sub == null)
            {
                _db.TenantSubscriptions.Add(new TenantSubscription
                {
                    Id = Guid.NewGuid(),
                    TenantId = order.TenantId,
                    SubscriptionPlanId = plan.Id,
                    Status = "Active",
                    StartedAt = now,
                    ExpiresAt = newExpiry,
                    IsAutoRenew = false, // manual pay-per-cycle (Phase 2) — no auto-debit yet
                    CreatedAt = now,
                });
            }
            else
            {
                sub.SubscriptionPlanId = plan.Id;
                sub.Status = "Active";
                sub.ExpiresAt = newExpiry;
                sub.UpdatedAt = now;
            }
            await _db.SaveChangesAsync(ct);

            // Ensure the plan's modules + admin grants are present (idempotent, additive).
            await TenantProvisioning.SeedTenantModulesAsync(_db, order.TenantId, RbacCatalog.ModulesForPlan(plan.Tier), order.CreatedBy);
            await TenantProvisioning.SeedRolePermissionsAsync(_db, order.TenantId, order.CreatedBy);
        }

        // ── Audit helpers ──────────────────────────────────────────────────────────

        private async Task TryMarkFailedAsync(string eventId, RzpEvent evt, string rawBody, string error, CancellationToken ct)
        {
            // Record the failure on its OWN connection/transaction so it survives the rollback.
            try
            {
                var existing = await _db.WebhookEvents.FirstOrDefaultAsync(e => e.Provider == Provider && e.EventId == eventId, ct);
                if (existing != null)
                {
                    existing.ProcessingStatus = WebhookProcessingStatus.Failed;
                    existing.Error = Truncate(error, 500);
                }
                else
                {
                    _db.WebhookEvents.Add(new WebhookEvent
                    {
                        Provider = Provider,
                        EventId = eventId,
                        EventType = evt.EventType ?? "unknown",
                        SignatureVerified = true,
                        ProcessingStatus = WebhookProcessingStatus.Failed,
                        RazorpayPaymentId = evt.PaymentId,
                        RazorpayOrderId = evt.OrderId,
                        PayloadJson = rawBody,
                        Error = Truncate(error, 500),
                        ReceivedAt = DateTime.UtcNow,
                    });
                }
                await _db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist Failed state for Razorpay webhook {EventId}.", eventId);
            }
        }

        private async Task TryRecordIgnoredAsync(string? eventIdHeader, string rawBody, string reason, CancellationToken ct)
        {
            try
            {
                var eventId = !string.IsNullOrWhiteSpace(eventIdHeader) ? eventIdHeader!.Trim() : DeterministicFallbackId(rawBody);
                if (await _db.WebhookEvents.AnyAsync(e => e.Provider == Provider && e.EventId == eventId, ct)) return;

                _db.WebhookEvents.Add(new WebhookEvent
                {
                    Provider = Provider,
                    EventId = eventId,
                    EventType = "unknown",
                    SignatureVerified = false,
                    ProcessingStatus = WebhookProcessingStatus.Ignored,
                    PayloadJson = rawBody,
                    Error = reason,
                    ReceivedAt = DateTime.UtcNow,
                    ProcessedAt = DateTime.UtcNow,
                });
                await _db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to record ignored Razorpay webhook (reason: {Reason}).", reason);
            }
        }

        // ── Parsing ────────────────────────────────────────────────────────────────

        private sealed record RzpEvent(
            string? EventType, string? PaymentId, string? OrderId, string? RefundId,
            long? AmountPaise, long? FeePaise, long? TaxPaise, string? Currency, string? Method, DateTime? CreatedAt,
            long? RefundAmountPaise = null);

        private static RzpEvent ParsePayload(string rawBody)
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                var root = doc.RootElement;
                string? eventType = root.TryGetProperty("event", out var ev) ? ev.GetString() : null;

                string? paymentId = null, orderId = null, refundId = null, currency = null, method = null;
                long? amount = null, fee = null, tax = null, refundAmount = null;
                DateTime? createdAt = null;

                if (root.TryGetProperty("payload", out var payload))
                {
                    if (payload.TryGetProperty("payment", out var pay) && pay.TryGetProperty("entity", out var e))
                    {
                        paymentId = GetString(e, "id");
                        orderId = GetString(e, "order_id");
                        currency = GetString(e, "currency");
                        method = GetString(e, "method");
                        amount = GetLong(e, "amount");
                        fee = GetLong(e, "fee");
                        tax = GetLong(e, "tax");
                        var unix = GetLong(e, "created_at");
                        if (unix is { } u) createdAt = DateTimeOffset.FromUnixTimeSeconds(u).UtcDateTime;
                    }
                    if (payload.TryGetProperty("refund", out var rf) && rf.TryGetProperty("entity", out var re))
                    {
                        refundId = GetString(re, "id");
                        paymentId ??= GetString(re, "payment_id");
                        refundAmount = GetLong(re, "amount");
                        currency ??= GetString(re, "currency");
                    }
                    if (orderId == null && payload.TryGetProperty("order", out var ord) && ord.TryGetProperty("entity", out var oe))
                        orderId = GetString(oe, "id");
                }
                return new RzpEvent(eventType, paymentId, orderId, refundId, amount, fee, tax, currency, method, createdAt, refundAmount);
            }
            catch (JsonException)
            {
                return new RzpEvent(null, null, null, null, null, null, null, null, null, null);
            }
        }

        private static string? GetString(JsonElement el, string prop)
            => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static long? GetLong(JsonElement el, string prop)
            => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

        private static decimal? FromPaise(long? paise) => paise.HasValue ? paise.Value / 100m : null;

        private static string DeterministicFallbackId(string rawBody)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawBody));
            return "body:" + Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max);

        /// <summary>
        /// True only for a genuine idempotency race — see <see cref="BillingIdempotency"/> for why
        /// anything else must stay an error rather than a silent no-op.
        /// </summary>
        private static bool IsIdempotencyRace(DbUpdateException ex)
            => ex.InnerException is PostgresException pg
               && BillingIdempotency.IsRace(pg.SqlState, pg.ConstraintName);
    }
}
