using System;

namespace KTransport.API.Services.Billing
{
    /// <summary>
    /// Decides whether a Postgres unique violation means "another delivery already recorded this
    /// exact thing" (a harmless race) or a real failure.
    ///
    /// The distinction is money-critical. The webhook and the reconciliation sweep both record a
    /// payment and grant entitlement inside one transaction, and both treat a race as a silent
    /// no-op: the webhook answers 200, which tells Razorpay to stop retrying. So misclassifying a
    /// real error as a race ends the delivery for good — the gateway has the money, the tenant has
    /// nothing, and the only trace is an INFO line saying a duplicate was skipped.
    ///
    /// This used to accept any unique violation at all. Because the grant reseeds RBAC in the same
    /// transaction, a collision on an unrelated constraint (role_permissions) rolled back the
    /// payment row, the order status and the entitlement, and was reported as a duplicate.
    ///
    /// Kept as a separate, primitive-typed helper so it is unit-testable without constructing a
    /// PostgresException — the same reason RazorpaySignature is its own class.
    /// </summary>
    public static class BillingIdempotency
    {
        /// <summary>Postgres SQLSTATE for unique_violation.</summary>
        public const string UniqueViolationSqlState = "23505";

        /// <summary>
        /// The only constraints whose violation is a genuine idempotency race: the two-layer
        /// idempotency of ADR razorpay-subscription-billing §2, plus the refund key where our
        /// API-initiated refund and the later webhook converge on one row.
        /// </summary>
        public static readonly string[] Constraints =
        {
            "billing_payments_rzp_payment_uq",
            "webhook_events_provider_event_uq",
            "billing_refunds_rzp_refund_uq",
        };

        /// <summary>
        /// True only for a unique violation on one of <see cref="Constraints"/>. An unknown or
        /// missing constraint name is deliberately NOT a race: an error we cannot attribute must
        /// surface and be retried, never be swallowed as a duplicate.
        /// </summary>
        public static bool IsRace(string? sqlState, string? constraintName)
        {
            if (!string.Equals(sqlState, UniqueViolationSqlState, StringComparison.Ordinal))
                return false;
            if (string.IsNullOrEmpty(constraintName))
                return false;

            foreach (var known in Constraints)
                if (string.Equals(constraintName, known, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }
    }
}
