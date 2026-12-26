using KTransport.API.Services.Billing;
using Xunit;

namespace KTransport.API.Tests.Services;

/// <summary>
/// Regression: a captured Razorpay payment granted nothing, repeatedly, and logged only
/// "lost a race with the webhook".
///
/// The grant reseeds RBAC inside the same transaction as the payment insert. On a tenant with
/// revoked role_permissions rows the reseed collided with a legacy total UNIQUE constraint, and
/// the old classifier accepted ANY unique violation as proof that another delivery had already
/// done the work. The transaction rolled back — payment row, order status, entitlement — and the
/// webhook answered 200, which tells Razorpay to stop retrying. Money at the gateway, nothing
/// granted, no error anywhere.
///
/// So the rule under test is deliberately strict: a race is only a violation of one of the three
/// keys that exist to make redelivery safe. Everything else, including anything unattributable,
/// must stay an error so it is retried.
/// </summary>
public class BillingIdempotencyTests
{
    private const string Unique = BillingIdempotency.UniqueViolationSqlState;

    [Theory]
    [InlineData("billing_payments_rzp_payment_uq")]
    [InlineData("webhook_events_provider_event_uq")]
    [InlineData("billing_refunds_rzp_refund_uq")]
    public void The_three_idempotency_keys_are_races(string constraint)
    {
        Assert.True(BillingIdempotency.IsRace(Unique, constraint));
    }

    [Fact]
    public void A_collision_in_the_rbac_reseed_is_NOT_a_race()
    {
        // The exact constraint that caused the incident, and its partial sibling.
        Assert.False(BillingIdempotency.IsRace(Unique, "uq_role_permissions_role_perm"));
        Assert.False(BillingIdempotency.IsRace(Unique, "role_permissions_tenant_role_perm_key"));
        Assert.False(BillingIdempotency.IsRace(Unique, "tenant_modules_tenant_module_active_uq"));
    }

    [Fact]
    public void An_unattributable_violation_is_NOT_a_race()
    {
        // Npgsql does not always populate ConstraintName. Swallowing those would reintroduce the
        // original failure mode, so they must be treated as real errors and retried.
        Assert.False(BillingIdempotency.IsRace(Unique, null));
        Assert.False(BillingIdempotency.IsRace(Unique, ""));
    }

    [Theory]
    [InlineData("23503")] // foreign_key_violation
    [InlineData("23502")] // not_null_violation
    [InlineData("40001")] // serialization_failure
    [InlineData(null)]
    public void Only_unique_violations_qualify(string? sqlState)
    {
        Assert.False(BillingIdempotency.IsRace(sqlState, "billing_payments_rzp_payment_uq"));
    }

    [Fact]
    public void Constraint_matching_ignores_case()
    {
        Assert.True(BillingIdempotency.IsRace(Unique, "BILLING_PAYMENTS_RZP_PAYMENT_UQ"));
    }

    [Fact]
    public void A_primary_key_collision_is_not_treated_as_a_duplicate_delivery()
    {
        Assert.False(BillingIdempotency.IsRace(Unique, "billing_payments_pkey"));
        Assert.False(BillingIdempotency.IsRace(Unique, "webhook_events_pkey"));
    }
}
