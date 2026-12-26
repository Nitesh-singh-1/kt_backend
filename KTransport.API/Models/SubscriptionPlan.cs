using System;
using System.Collections.Generic;
using KTransport.API.Common;

namespace KTransport.API.Models
{
    public class SubscriptionPlan
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Name { get; set; } = string.Empty;

        public string Tier { get; set; } = "Starter"; // Starter, Professional, Enterprise

        public string Description { get; set; } = string.Empty;

        public int MaxVehicles { get; set; } = 10;

        public int MaxUsers { get; set; } = 5;

        public int MaxMonthlyShipments { get; set; } = 200;

        public int StorageLimitMB { get; set; } = 5120;

        public decimal MonthlyPrice { get; set; } = 0.0m;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public virtual ICollection<TenantSubscription> TenantSubscriptions { get; set; } = new List<TenantSubscription>();

        /// <summary>Purchasable durations for this plan. See <see cref="SubscriptionPlanCycle"/>.</summary>
        public virtual ICollection<SubscriptionPlanCycle> Cycles { get; set; } = new List<SubscriptionPlanCycle>();
    }

    /// <summary>
    /// One purchasable duration of a plan (1 / 3 / 6 / 12 months) and the total charged for it.
    /// Its own table rather than price columns on <see cref="SubscriptionPlan"/>: those would be
    /// three related nullables (DB Rule 5) and would mix pricing with capability limits (Rule 2).
    ///
    /// The DISCOUNT IS NOT STORED — it is derived as (MonthlyPrice x Months) - Price at read time.
    /// Storing both invites them to drift, and only one of the two is what we actually charge.
    /// See ADR .agent/specs/decisions/multi-month-billing-cycles.md.
    /// </summary>
    public class SubscriptionPlanCycle
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public Guid SubscriptionPlanId { get; set; }

        public virtual SubscriptionPlan? SubscriptionPlan { get; set; }

        /// <summary>Number of months this purchase buys. Unique per plan.</summary>
        public int Months { get; set; } = 1;

        /// <summary>TOTAL price for the whole cycle in rupees — not per month.</summary>
        public decimal Price { get; set; }

        /// <summary>A withdrawn cycle is deactivated, never deleted: orders reference its terms.</summary>
        public bool IsActive { get; set; } = true;

        public int DisplayOrder { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    public class TenantSubscription : ITenantScopedEntity
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public Guid TenantId { get; set; }

        public virtual Tenant? Tenant { get; set; }

        public Guid SubscriptionPlanId { get; set; }

        public virtual SubscriptionPlan? SubscriptionPlan { get; set; }

        public string Status { get; set; } = "Active"; // Active, Trialing, Expired, Suspended

        public DateTime StartedAt { get; set; } = DateTime.UtcNow;

        public DateTime? ExpiresAt { get; set; }

        public bool IsAutoRenew { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }
}
