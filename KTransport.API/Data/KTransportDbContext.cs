using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KTransport.API.Common;
using KTransport.API.Models;
using KTransport.API.Models.Billing;
using KTransport.API.Services;
using Microsoft.EntityFrameworkCore;

namespace KTransport.API.Data;

public partial class KTransportDbContext : DbContext
{
    private readonly ITenantContext? _tenantContext;

    static KTransportDbContext()
    {
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
    }

    public KTransportDbContext()
    {
    }

    public KTransportDbContext(DbContextOptions<KTransportDbContext> options, ITenantContext? tenantContext = null)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    public virtual DbSet<Tenant> Tenants { get; set; }
    public virtual DbSet<BillType> BillTypes { get; set; }
    public virtual DbSet<Charge> Charges { get; set; }
    public virtual DbSet<Challan> Challans { get; set; }
    public virtual DbSet<ChallanDetail> ChallanDetails { get; set; }

    public virtual DbSet<GoodsDetail> GoodsDetails { get; set; }
    public virtual DbSet<GstBill> GstBills { get; set; }
    public virtual DbSet<User> Users { get; set; }
    public virtual DbSet<WithoutGstBill> WithoutGstBills { get; set; }

    public virtual DbSet<Shipment> Shipments { get; set; }
    public virtual DbSet<ShipmentItem> ShipmentItems { get; set; }
    public virtual DbSet<ShipmentChargeItem> ShipmentChargeItems { get; set; }
    public virtual DbSet<ChargeType> ChargeTypes { get; set; }
    public virtual DbSet<ShipmentStatusHistory> ShipmentStatusHistories { get; set; }
    public virtual DbSet<NumberingSequence> NumberingSequences { get; set; }
    public virtual DbSet<Party> Parties { get; set; }
    public virtual DbSet<Invoice> Invoices { get; set; }
    public virtual DbSet<InvoiceItem> InvoiceItems { get; set; }
    public virtual DbSet<Vehicle> Vehicles { get; set; }
    public virtual DbSet<Driver> Drivers { get; set; }
    public virtual DbSet<Location> Locations { get; set; }
    public virtual DbSet<Trip> Trips { get; set; }
    public virtual DbSet<TripShipment> TripShipments { get; set; }
    public virtual DbSet<TripExpense> TripExpenses { get; set; }
    public virtual DbSet<TripSettlement> TripSettlements { get; set; }
    public virtual DbSet<Vendor> Vendors { get; set; }
    public virtual DbSet<LorryHireContract> LorryHireContracts { get; set; }
    public virtual DbSet<PodRecord> PodRecords { get; set; }

    public virtual DbSet<ShipmentPayment> ShipmentPayments { get; set; }
    public virtual DbSet<FreightRateCard> FreightRateCards { get; set; }
    public virtual DbSet<VehicleMaintenance> VehicleMaintenances { get; set; }
    public virtual DbSet<Quotation> Quotations { get; set; }
    public virtual DbSet<VendorRateContract> VendorRateContracts { get; set; }
    public virtual DbSet<Tyre> Tyres { get; set; }
    public virtual DbSet<SparePart> SpareParts { get; set; }
    public virtual DbSet<VehicleLoan> VehicleLoans { get; set; }
    public virtual DbSet<EmptyTripLog> EmptyTripLogs { get; set; }
    public virtual DbSet<DriverLedgerEntry> DriverLedgerEntries { get; set; }
    public virtual DbSet<VehicleInsuranceClaim> VehicleInsuranceClaims { get; set; }
    public virtual DbSet<CargoClaim> CargoClaims { get; set; }
    public virtual DbSet<TenantSetting> TenantSettings { get; set; }
    public virtual DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }

    public virtual DbSet<SubscriptionPlanCycle> SubscriptionPlanCycles { get; set; }
    public virtual DbSet<TenantSubscription> TenantSubscriptions { get; set; }
    public virtual DbSet<ConsignmentInvoiceReference> ConsignmentInvoiceReferences { get; set; }
    public virtual DbSet<Manifest> Manifests { get; set; }
    public virtual DbSet<ManifestItem> ManifestItems { get; set; }
    public virtual DbSet<AuditLog> AuditLogs { get; set; }
    public virtual DbSet<VerificationCode> VerificationCodes { get; set; }
    public virtual DbSet<Invitation> Invitations { get; set; }
    public virtual DbSet<RefreshToken> RefreshTokens { get; set; }
    public virtual DbSet<PaymentModeMaster> PaymentModes { get; set; }

    // Razorpay subscription billing (ADR razorpay-subscription-billing)
    public virtual DbSet<BillingCustomer> BillingCustomers { get; set; }
    public virtual DbSet<BillingOrder> BillingOrders { get; set; }
    public virtual DbSet<BillingPayment> BillingPayments { get; set; }
    public virtual DbSet<BillingRefund> BillingRefunds { get; set; }
    public virtual DbSet<WebhookEvent> WebhookEvents { get; set; }

    public override int SaveChanges()
    {
        TrackShipmentStatusChanges();
        ApplyTenantId();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        TrackShipmentStatusChanges();
        ApplyTenantId();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void ApplyTenantId()
    {
        var entries = ChangeTracker.Entries<ITenantScopedEntity>()
            .Where(e => e.State == EntityState.Added && e.Entity.TenantId == Guid.Empty)
            .ToList();

        if (entries.Count == 0) return;

        // A tenant-scoped row is being inserted with no tenant resolved. Since TenantContext
        // stopped falling back to the demo tenant for unauthenticated callers, this can only
        // mean a genuine bug: an anonymous (or background) code path is writing tenant data
        // without first resolving whose it is. Writing Guid.Empty would silently create orphan
        // rows that no tenant can ever see — far worse than failing here, so fail loudly.
        if (_tenantContext == null || !_tenantContext.HasTenant)
        {
            var kinds = string.Join(", ", entries.Select(e => e.Entity.GetType().Name).Distinct());
            throw new InvalidOperationException(
                $"Refusing to insert tenant-scoped rows ({kinds}) with no tenant in context. "
                + "Resolve the tenant first (JWT claim, or ITenantContext.SetTenantId after "
                + "establishing it server-side) before saving.");
        }

        foreach (var entry in entries)
        {
            entry.Entity.TenantId = _tenantContext.CurrentTenantId;
        }
    }

    /// <summary>
    /// Appends a <see cref="ShipmentStatusHistory"/> row whenever a tracked
    /// Shipment's <c>Status</c> actually changes. Centralised here so every
    /// transition — in Manifest / Pod / Trip / Invoice / Shipment services, and
    /// any future caller — is logged without each site having to remember to do
    /// it. This history is what the public tracking timeline
    /// (<c>GET /api/tracking/{lr}</c>) renders. No GPS: "location" is the
    /// relevant branch / hub. TenantId is stamped by <see cref="ApplyTenantId"/>
    /// which runs immediately after this.
    /// </summary>
    private void TrackShipmentStatusChanges()
    {
        var changed = ChangeTracker.Entries<Shipment>()
            .Where(e => e.State == EntityState.Modified)
            .ToList();

        foreach (var entry in changed)
        {
            var statusProp = entry.Property(e => e.Status);
            if (!statusProp.IsModified) continue;

            var from = (ShipmentStatus)statusProp.OriginalValue!;
            var to = (ShipmentStatus)statusProp.CurrentValue!;
            if (from == to) continue;

            var s = entry.Entity;
            ShipmentStatusHistories.Add(new ShipmentStatusHistory
            {
                ShipmentId = s.Id,
                FromStatus = from,
                ToStatus = to,
                Location = DeriveTrackingLocation(s, to),
                Remarks = DeriveTrackingRemark(s, to),
                ChangedAt = DateTime.UtcNow
            });
        }
    }

    private static string? DeriveTrackingLocation(Shipment s, ShipmentStatus to) => to switch
    {
        ShipmentStatus.OutForDelivery => s.ToLocation,
        ShipmentStatus.Delivered => s.ToLocation,
        _ => s.FromLocation
    };

    private static string DeriveTrackingRemark(Shipment s, ShipmentStatus to) => to switch
    {
        ShipmentStatus.Booked => "Booking confirmed",
        ShipmentStatus.Manifested => string.IsNullOrWhiteSpace(s.TruckNo)
            ? "Loaded / manifest prepared"
            : $"Loaded into vehicle {s.TruckNo}",
        ShipmentStatus.InTransit => string.IsNullOrWhiteSpace(s.TruckNo)
            ? "Dispatched / in transit"
            : $"Dispatched on vehicle {s.TruckNo}",
        ShipmentStatus.OutForDelivery => "Arrived at destination hub; out for delivery",
        ShipmentStatus.Delivered => "Delivered to consignee",
        ShipmentStatus.Returned => "Returned to origin",
        ShipmentStatus.Cancelled => "Booking cancelled",
        _ => $"Status updated to {to}"
    };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tenants_pkey");
            entity.ToTable("tenants");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Name).HasMaxLength(150).HasColumnName("name");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("updated_at");

            entity.HasData(new Tenant
            {
                Id = TenantContext.DefaultTenantId,
                Name = "Default Organization",
                Code = "DEFAULT",
                IsActive = true,
                CreatedAt = DateTime.Parse("2026-04-03 15:56:50.696525")
            });
        });

        modelBuilder.Entity<Charge>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("charges_pkey");

            entity.ToTable("charges");

            entity.HasIndex(e => e.BillId, "charges_bill_id_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("tenant_id");
            entity.Property(e => e.BillId).HasColumnName("bill_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.DdCharge)
                .HasPrecision(12, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("dd_charge");
            entity.Property(e => e.Freight)
                .HasPrecision(12, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("freight");
            entity.Property(e => e.GrandTotal)
                .HasPrecision(12, 2)
                .HasColumnName("grand_total");
            entity.Property(e => e.Hamali)
                .HasPrecision(12, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("hamali");
            entity.Property(e => e.OtherCharge)
                .HasPrecision(12, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("other_charge");
            entity.Property(e => e.ServiceCharge)
                .HasPrecision(12, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("service_charge");
            entity.Property(e => e.StCharge)
                .HasPrecision(12, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("st_charge");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Bill).WithOne(p => p.Charge)
                .HasForeignKey<Charge>(d => d.BillId)
                .HasConstraintName("fk_charges_bill");
        });

        modelBuilder.Entity<GoodsDetail>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("goods_details_pkey");

            entity.ToTable("goods_details");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("tenant_id");
            entity.Property(e => e.Article)
                .HasMaxLength(100)
                .HasColumnName("article");
            entity.Property(e => e.BillId).HasColumnName("bill_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Rate)
                .HasPrecision(10, 2)
                .HasColumnName("rate");
            entity.Property(e => e.Weight)
                .HasPrecision(10, 2)
                .HasColumnName("weight");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Bill).WithMany(p => p.GoodsDetails)
                .HasForeignKey(d => d.BillId)
                .HasConstraintName("fk_goods_bill");
        });

        modelBuilder.Entity<GstBill>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("gst_bills_pkey");

            entity.ToTable("gst_bills");

            entity.HasIndex(e => e.GrNo, "gst_bills_gr_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("tenant_id");
            entity.Property(e => e.BookingClerk)
                .HasMaxLength(100)
                .HasColumnName("booking_clerk");
            entity.Property(e => e.ConsigneeAddress).HasColumnName("consignee_address");
            entity.Property(e => e.ConsigneeGstNo)
                .HasMaxLength(20)
                .HasColumnName("consignee_gst_no");
            entity.Property(e => e.ConsigneeMobile)
                .HasMaxLength(15)
                .HasColumnName("consignee_mobile");
            entity.Property(e => e.ConsigneeName)
                .HasMaxLength(100)
                .HasColumnName("consignee_name");
            entity.Property(e => e.ConsignerGstNo)
                .HasMaxLength(20)
                .HasColumnName("consigner_gst_no");
            entity.Property(e => e.ConsignerMobile)
                .HasMaxLength(15)
                .HasColumnName("consigner_mobile");
            entity.Property(e => e.ConsignerName)
                .HasMaxLength(100)
                .HasColumnName("consigner_name");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.DeliveryStatus)
                .HasMaxLength(20)
                .HasColumnName("delivery_status");
            entity.Property(e => e.FromLocation)
                .HasMaxLength(100)
                .HasColumnName("from_location");
            entity.Property(e => e.GoodsValue)
                .HasPrecision(12, 2)
                .HasColumnName("goods_value");
            entity.Property(e => e.GrDate).HasColumnName("gr_date");
            entity.Property(e => e.GrNo)
                .HasMaxLength(20)
                .HasColumnName("gr_no");
            entity.Property(e => e.GstPaidBy)
                .HasMaxLength(20)
                .HasColumnName("gst_paid_by");
            entity.Property(e => e.InvoiceDate).HasColumnName("invoice_date");
            entity.Property(e => e.InvoiceNo)
                .HasMaxLength(50)
                .HasColumnName("invoice_no");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Paid)
                .HasPrecision(12, 2)
                .HasColumnName("paid");
            entity.Property(e => e.Remarks).HasColumnName("remarks");
            entity.Property(e => e.Tbb)
                .HasPrecision(12, 2)
                .HasColumnName("tbb");
            entity.Property(e => e.ToLocation)
                .HasMaxLength(100)
                .HasColumnName("to_location");
            entity.Property(e => e.ToPay)
                .HasPrecision(12, 2)
                .HasColumnName("to_pay");
            entity.Property(e => e.TotalAmount)
                .HasPrecision(12, 2)
                .HasColumnName("total_amount");
            entity.Property(e => e.TruckNo)
                .HasMaxLength(20)
                .HasColumnName("truck_no");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(d => d.Consigneeraddress).HasMaxLength(200).HasColumnName("consigneeraddress");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany(p => p.GstBills)
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_gst_bills_tenant");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.GstBillCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_created_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.GstBillUpdatedByNavigations)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_updated_by");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("users_pkey");

            entity.ToTable("users");

            // RBAC clean-slate: per-tenant username uniqueness (two tenants may
            // each have an "admin"). The functional lower(username) form is
            // installed by the RbacMenuConsolidation migration; this model index
            // is the EF-visible stand-in.
            entity.HasIndex(e => new { e.TenantId, e.Username }, "users_tenant_username_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("tenant_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.FullName)
                .HasMaxLength(100)
                .HasColumnName("full_name");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Mobile)
                .HasMaxLength(10)
                .HasColumnName("mobile");
            entity.Property(e => e.Email)
                .HasMaxLength(150)
                .HasColumnName("email");
            entity.Property(e => e.Password)
                .HasMaxLength(255)
                .HasColumnName("password");
            // RBAC clean-slate: users.role is dropped as an authorization source.
            // The C# property is kept as an in-memory DERIVED display primary-role
            // (resolved from user_roles at token issue), but is NOT a mapped column.
            entity.Ignore(e => e.Role);
            entity.Property(e => e.Username)
                .HasMaxLength(50)
                .HasColumnName("username");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany(p => p.Users)
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_users_tenant");

            entity.HasData(new User
            {
                Id = 1,
                TenantId = TenantContext.DefaultTenantId,
                Username = "admin",
                Password = "$2a$11$0aBw4j5tM1Ew2k5hF8O/TehI5jY9K2HkZ0K6o0tM6dYp/1R9Gq8m6", // admin123
                FullName = "Kundan Kumar",
                IsActive = true,
                CreatedAt = DateTime.Parse("2026-04-03 15:56:50.696525"),
                Mobile = "9504600060"
            });
        });

        modelBuilder.Entity<WithoutGstBill>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("without_gst_bills_pkey");

            entity.ToTable("without_gst_bills");

            entity.HasIndex(e => e.GrNo, "without_gst_bills_gr_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("tenant_id");
            entity.Property(e => e.BookingClerk)
                .HasMaxLength(100)
                .HasColumnName("booking_clerk");
            entity.Property(e => e.ConsigneeAddress).HasColumnName("consignee_address");
            entity.Property(e => e.ConsigneeMobile)
                .HasMaxLength(15)
                .HasColumnName("consignee_mobile");
            entity.Property(e => e.ConsigneeName)
                .HasMaxLength(100)
                .HasColumnName("consignee_name");
            entity.Property(e => e.ConsignerMobile)
                .HasMaxLength(15)
                .HasColumnName("consigner_mobile");
            entity.Property(e => e.ConsignerName)
                .HasMaxLength(100)
                .HasColumnName("consigner_name");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.DeliveryStatus)
                .HasMaxLength(20)
                .HasColumnName("delivery_status");
            entity.Property(e => e.FromLocation)
                .HasMaxLength(100)
                .HasColumnName("from_location");
            entity.Property(e => e.GoodsValue)
                .HasPrecision(12, 2)
                .HasColumnName("goods_value");
            entity.Property(e => e.GrDate).HasColumnName("gr_date");
            entity.Property(e => e.GrNo)
                .HasMaxLength(20)
                .HasColumnName("gr_no");
            entity.Property(e => e.InvoiceDate).HasColumnName("invoice_date");
            entity.Property(e => e.InvoiceNo)
                .HasMaxLength(50)
                .HasColumnName("invoice_no");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Paid)
                .HasPrecision(12, 2)
                .HasColumnName("paid");
            entity.Property(e => e.Remarks).HasColumnName("remarks");
            entity.Property(e => e.Tbb)
                .HasPrecision(12, 2)
                .HasColumnName("tbb");
            entity.Property(e => e.ToLocation)
                .HasMaxLength(100)
                .HasColumnName("to_location");
            entity.Property(e => e.ToPay)
                .HasPrecision(12, 2)
                .HasColumnName("to_pay");
            entity.Property(e => e.TotalAmount)
                .HasPrecision(12, 2)
                .HasColumnName("total_amount");
            entity.Property(e => e.TruckNo)
                .HasMaxLength(20)
                .HasColumnName("truck_no");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany(p => p.WithoutGstBills)
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_wgst_tenant");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.WithoutGstBillCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_wgst_created_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.WithoutGstBillUpdatedByNavigations)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_wgst_updated_by");
        });

        modelBuilder.Entity<BillType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("BillType_pkey");

            entity.ToTable("BillType");

            entity.Property(e => e.Id)
                .HasColumnName("Id")
                .ValueGeneratedNever();

            entity.Property(e => e.Name)
                .HasMaxLength(50)
                .HasColumnName("Name");
        });

        modelBuilder.Entity<Challan>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("challan_pkey");

            entity.ToTable("challan");

            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("TenantId");
            entity.Property(e => e.ChallanNo)
                .HasMaxLength(50)
                .HasColumnName("ChallanNo");
            entity.Property(e => e.ChallanDate).HasColumnName("ChallanDate");
            entity.Property(e => e.LorryNo)
                .HasMaxLength(50)
                .HasColumnName("LorryNo");
            entity.Property(e => e.DriverName)
                .HasMaxLength(100)
                .HasColumnName("DriverName");
            entity.Property(e => e.VoiceDriverName)
                .HasMaxLength(100)
                .HasColumnName("VoiceDriverName");
            entity.Property(e => e.FromLocation)
                .HasMaxLength(100)
                .HasColumnName("FromLocation");
            entity.Property(e => e.ToLocation)
                .HasMaxLength(100)
                .HasColumnName("ToLocation");
            entity.Property(e => e.Remarks).HasColumnName("Remarks");
            entity.Property(e => e.IsDeleted)
                .HasDefaultValue(false)
                .HasColumnName("IsDeleted");
            entity.Property(e => e.CreatedDate)
                .HasDefaultValueSql("now()")
                .HasColumnType("timestamp with time zone")
                .HasColumnName("CreatedDate");
            entity.Property(e => e.CreatedBy).HasColumnName("CreatedBy");
            entity.Property(e => e.ModifiedDate)
                .HasColumnType("timestamp with time zone")
                .HasColumnName("ModifiedDate");
            entity.Property(e => e.ModifiedBy).HasColumnName("ModifiedBy");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany(p => p.Challans)
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_challan_tenant");

            entity.HasOne(d => d.CreatedByNavigation)
                .WithMany(p => p.ChallanCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull);

            entity.HasOne(d => d.ModifiedByNavigation)
                .WithMany(p => p.ChallanModifiedByNavigations)
                .HasForeignKey(d => d.ModifiedBy)
                .OnDelete(DeleteBehavior.ClientSetNull);
        });

        modelBuilder.Entity<ChallanDetail>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("challanDetail_pkey");

            entity.ToTable("challandetail");

            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.TenantId)
                .HasDefaultValue(TenantContext.DefaultTenantId)
                .HasColumnName("TenantId");
            entity.Property(e => e.ChallanId).HasColumnName("ChallanId");
            entity.Property(e => e.BillNo)
                .HasMaxLength(50)
                .HasColumnName("BillNo");
            entity.Property(e => e.Quantity).HasColumnName("Quantity");
            entity.Property(e => e.Destination)
                .HasMaxLength(100)
                .HasColumnName("Destination");
            entity.Property(e => e.FreightAmount)
                .HasPrecision(18, 2)
                .HasColumnName("FreightAmount");
            entity.Property(e => e.BillTypeId).HasColumnName("BillTypeId");
            entity.Property(e => e.ConsigneeName)
                .HasMaxLength(200)
                .HasColumnName("ConsigneeName");
            entity.Property(e => e.Remarks)
                .HasMaxLength(500)
                .HasColumnName("Remarks");
            entity.Property(e => e.IsDeleted)
                .HasDefaultValue(false)
                .HasColumnName("IsDeleted");
            entity.Property(e => e.CreatedDate)
                .HasDefaultValueSql("now()")
                .HasColumnType("timestamp with time zone")
                .HasColumnName("CreatedDate");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Challan)
                .WithMany(p => p.ChallanDetails)
                .HasForeignKey(d => d.ChallanId)
                .HasConstraintName("FK_ChallanDetail_Challan");

            entity.HasOne(d => d.BillType)
                .WithMany(p => p.ChallanDetails)
                .HasForeignKey(d => d.BillTypeId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_ChallanDetail_BillType");
        });

        modelBuilder.Entity<ChargeType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("charge_types_pkey");
            entity.ToTable("charge_types");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.Name).HasMaxLength(100).HasColumnName("name");
            entity.Property(e => e.DefaultAmount).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("default_amount");
            entity.Property(e => e.IsTaxable).HasDefaultValue(false).HasColumnName("is_taxable");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_charge_types_tenant");

            // Seed standard default charge types
            entity.HasData(
                new ChargeType { Id = 1, TenantId = TenantConstants.DefaultTenantId, Code = "FREIGHT", Name = "Base Freight", DefaultAmount = 0, IsTaxable = true, IsActive = true },
                new ChargeType { Id = 2, TenantId = TenantConstants.DefaultTenantId, Code = "HAMALI", Name = "Loading / Hamali", DefaultAmount = 0, IsTaxable = false, IsActive = true },
                new ChargeType { Id = 3, TenantId = TenantConstants.DefaultTenantId, Code = "DOOR_DELIVERY", Name = "Door Delivery (DD)", DefaultAmount = 0, IsTaxable = true, IsActive = true },
                new ChargeType { Id = 4, TenantId = TenantConstants.DefaultTenantId, Code = "STATION_CHARGE", Name = "Stationary / ST Charge", DefaultAmount = 0, IsTaxable = false, IsActive = true },
                new ChargeType { Id = 5, TenantId = TenantConstants.DefaultTenantId, Code = "TOLL_SURCHARGE", Name = "Toll & Surcharge", DefaultAmount = 0, IsTaxable = false, IsActive = true }
            );
        });

        modelBuilder.Entity<Shipment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("shipments_pkey");
            entity.ToTable("shipments");

            entity.HasIndex(e => new { e.TenantId, e.ShipmentNo }, "shipments_tenant_shipment_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentNo).HasMaxLength(50).HasColumnName("shipment_no");
            entity.Property(e => e.InvoiceNo).HasMaxLength(50).HasColumnName("invoice_no");
            entity.Property(e => e.ShipmentDate).HasColumnName("shipment_date");
            entity.Property(e => e.InvoiceDate).HasColumnName("invoice_date");
            entity.Property(e => e.FromLocation).HasMaxLength(150).HasColumnName("from_location");
            entity.Property(e => e.ToLocation).HasMaxLength(150).HasColumnName("to_location");
            entity.Property(e => e.TruckNo).HasMaxLength(30).HasColumnName("truck_no");
            entity.Property(e => e.TaxTreatment).HasConversion<int>().HasColumnName("tax_treatment");
            entity.Property(e => e.GstPaidBy).HasMaxLength(50).HasColumnName("gst_paid_by");

            entity.Property(e => e.ConsignorName).HasMaxLength(150).HasColumnName("consignor_name");
            entity.Property(e => e.ConsignorGstNo).HasMaxLength(30).HasColumnName("consignor_gst_no");
            entity.Property(e => e.ConsignorMobile).HasMaxLength(20).HasColumnName("consignor_mobile");
            entity.Property(e => e.ConsignorAddress).HasMaxLength(250).HasColumnName("consignor_address");

            entity.Property(e => e.ConsigneeName).HasMaxLength(150).HasColumnName("consignee_name");
            entity.Property(e => e.ConsigneeGstNo).HasMaxLength(30).HasColumnName("consignee_gst_no");
            entity.Property(e => e.ConsigneeMobile).HasMaxLength(20).HasColumnName("consignee_mobile");
            entity.Property(e => e.ConsigneeAddress).HasMaxLength(250).HasColumnName("consignee_address");

            entity.Property(e => e.GoodsValue).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("goods_value");
            entity.Property(e => e.PaymentTerm).HasConversion<int>().HasColumnName("payment_term");
            entity.Property(e => e.TotalFreight).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_freight");
            entity.Property(e => e.TotalOtherCharges).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_other_charges");
            entity.Property(e => e.TotalTaxAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_tax_amount");
            entity.Property(e => e.GrandTotal).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("grand_total");
            entity.Property(e => e.PaidAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("paid_amount");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.ConsignorPartyId).HasColumnName("consignor_party_id");
            entity.Property(e => e.ConsigneePartyId).HasColumnName("consignee_party_id");
            entity.Property(e => e.DueAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("due_amount");
            entity.Property(e => e.IsSettled).HasDefaultValue(false).HasColumnName("is_settled");
            entity.Property(e => e.IsPartialPayment).HasDefaultValue(false).HasColumnName("is_partial_payment");
            entity.Property(e => e.SettledReceivedAmount).HasPrecision(14, 2).HasColumnName("settled_received_amount");
            entity.Property(e => e.SettledDiscountAmount).HasPrecision(14, 2).HasColumnName("settled_discount_amount");
            entity.Property(e => e.DiscountReason).HasMaxLength(100).HasColumnName("discount_reason");
            entity.Property(e => e.DiscountRemarks).HasMaxLength(500).HasColumnName("discount_remarks");
            entity.Property(e => e.SettledPaymentMode).HasMaxLength(50).HasColumnName("settled_payment_mode");
            entity.Property(e => e.SettlementReferenceNo).HasMaxLength(100).HasColumnName("settlement_reference_no");
            entity.Property(e => e.DeliveredTo).HasMaxLength(150).HasColumnName("delivered_to");
            entity.Property(e => e.DeliveryDate).HasColumnName("delivery_date");

            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.BookingClerk).HasMaxLength(100).HasColumnName("booking_clerk");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.Property(e => e.OriginHubId).HasColumnName("origin_hub_id");
            entity.Property(e => e.DestinationHubId).HasColumnName("destination_hub_id");
            entity.Property(e => e.CurrentHubId).HasColumnName("current_hub_id");
            entity.Property(e => e.DeliveryType).HasMaxLength(50).HasColumnName("delivery_type");
            entity.Property(e => e.EwayBillNo).HasMaxLength(50).HasColumnName("eway_bill_no");
            entity.Property(e => e.EwayBillValidUpto).HasColumnType("timestamp without time zone").HasColumnName("eway_bill_valid_upto");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_shipments_tenant");

            entity.HasOne(d => d.Invoice).WithMany(p => p.Shipments)
                .HasForeignKey(d => d.InvoiceId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipments_invoice");

            entity.HasOne(d => d.ConsignorParty).WithMany()
                .HasForeignKey(d => d.ConsignorPartyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipments_consignor_party");

            entity.HasOne(d => d.ConsigneeParty).WithMany()
                .HasForeignKey(d => d.ConsigneePartyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipments_consignee_party");

            entity.HasOne(d => d.OriginHub).WithMany()
                .HasForeignKey(d => d.OriginHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipments_origin_hub");

            entity.HasOne(d => d.DestinationHub).WithMany()
                .HasForeignKey(d => d.DestinationHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipments_destination_hub");

            entity.HasOne(d => d.CurrentHub).WithMany()
                .HasForeignKey(d => d.CurrentHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipments_current_hub");

            entity.HasOne(d => d.CreatedByNavigation).WithMany()
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_shipments_created_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany()
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_shipments_updated_by");
        });

        modelBuilder.Entity<PaymentModeMaster>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("payment_modes_pkey");
            entity.ToTable("payment_modes");

            entity.HasIndex(e => new { e.TenantId, e.Code }, "payment_modes_tenant_code_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.Name).HasMaxLength(100).HasColumnName("name");
            entity.Property(e => e.Description).HasMaxLength(250).HasColumnName("description");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<ShipmentItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("shipment_items_pkey");
            entity.ToTable("shipment_items");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.Article).HasMaxLength(150).HasColumnName("article");
            entity.Property(e => e.Description).HasMaxLength(300).HasColumnName("description");
            entity.Property(e => e.Weight).HasPrecision(12, 3).HasDefaultValue(0).HasColumnName("weight");
            entity.Property(e => e.Rate).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("rate");
            entity.Property(e => e.Quantity).HasDefaultValue(1).HasColumnName("quantity");
            entity.Property(e => e.TotalAmount).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("total_amount");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Shipment).WithMany(p => p.Items)
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_shipment_items_shipment");
        });

        modelBuilder.Entity<ShipmentChargeItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("shipment_charge_items_pkey");
            entity.ToTable("shipment_charge_items");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.ChargeTypeId).HasColumnName("charge_type_id");
            entity.Property(e => e.ChargeName).HasMaxLength(100).HasColumnName("charge_name");
            entity.Property(e => e.Amount).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("amount");
            entity.Property(e => e.IsTaxable).HasDefaultValue(false).HasColumnName("is_taxable");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Shipment).WithMany(p => p.ChargeItems)
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_shipment_charge_items_shipment");

            entity.HasOne(d => d.ChargeType).WithMany(p => p.ShipmentChargeItems)
                .HasForeignKey(d => d.ChargeTypeId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipment_charge_items_type");
        });

        modelBuilder.Entity<ShipmentStatusHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("shipment_status_history_pkey");
            entity.ToTable("shipment_status_history");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.FromStatus).HasConversion<int>().HasColumnName("from_status");
            entity.Property(e => e.ToStatus).HasConversion<int>().HasColumnName("to_status");
            entity.Property(e => e.Location).HasMaxLength(150).HasColumnName("location");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.ChangedByUserId).HasColumnName("changed_by_user_id");
            entity.Property(e => e.ChangedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("changed_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Shipment).WithMany(p => p.StatusHistory)
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_shipment_history_shipment");

            entity.HasOne(d => d.ChangedByUser).WithMany()
                .HasForeignKey(d => d.ChangedByUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_shipment_history_user");
        });

        modelBuilder.Entity<NumberingSequence>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("numbering_sequences_pkey");
            entity.ToTable("numbering_sequences");

            entity.HasIndex(e => new { e.TenantId, e.EntityType, e.Year }, "numbering_sequences_tenant_entity_year_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.EntityType).HasMaxLength(50).HasColumnName("entity_type");
            entity.Property(e => e.Prefix).HasMaxLength(20).HasColumnName("prefix");
            entity.Property(e => e.CurrentValue).HasDefaultValue(0).HasColumnName("current_value");
            entity.Property(e => e.Padding).HasDefaultValue(4).HasColumnName("padding");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.FormatPattern).HasMaxLength(100).HasDefaultValue("{PREFIX}-{YEAR}-{SEQ}").HasColumnName("format_pattern");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<Party>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("parties_pkey");
            entity.ToTable("parties");

            entity.HasIndex(e => new { e.TenantId, e.Name }, "parties_tenant_name_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Name).HasMaxLength(150).HasColumnName("name");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.GstNo).HasMaxLength(30).HasColumnName("gst_no");
            entity.Property(e => e.PanNo).HasMaxLength(20).HasColumnName("pan_no");
            entity.Property(e => e.Mobile).HasMaxLength(20).HasColumnName("mobile");
            entity.Property(e => e.Phone).HasMaxLength(30).HasColumnName("phone");
            entity.Property(e => e.Email).HasMaxLength(100).HasColumnName("email");
            entity.Property(e => e.Address).HasMaxLength(300).HasColumnName("address");
            entity.Property(e => e.City).HasMaxLength(100).HasColumnName("city");
            entity.Property(e => e.State).HasMaxLength(100).HasColumnName("state");
            entity.Property(e => e.Pincode).HasMaxLength(20).HasColumnName("pincode");
            entity.Property(e => e.PartyType).HasConversion<int>().HasColumnName("party_type");
            entity.Property(e => e.DefaultPaymentTerm).HasConversion<int>().HasColumnName("default_payment_term");
            entity.Property(e => e.CreditLimit).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("credit_limit");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_parties_tenant");
        });

        modelBuilder.Entity<Invoice>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invoices_pkey");
            entity.ToTable("invoices");

            entity.HasIndex(e => new { e.TenantId, e.InvoiceNo }, "invoices_tenant_invoice_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.InvoiceNo).HasMaxLength(50).HasColumnName("invoice_no");
            entity.Property(e => e.InvoiceDate).HasColumnName("invoice_date");
            entity.Property(e => e.DueDate).HasColumnName("due_date");
            entity.Property(e => e.PartyId).HasColumnName("party_id");
            entity.Property(e => e.PartyName).HasMaxLength(150).HasColumnName("party_name");
            entity.Property(e => e.PartyGstNo).HasMaxLength(30).HasColumnName("party_gst_no");
            entity.Property(e => e.PartyAddress).HasMaxLength(300).HasColumnName("party_address");
            entity.Property(e => e.SubTotal).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("sub_total");
            entity.Property(e => e.TaxRate).HasPrecision(6, 2).HasDefaultValue(0).HasColumnName("tax_rate");
            entity.Property(e => e.TaxAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("tax_amount");
            entity.Property(e => e.Discount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("discount");
            entity.Property(e => e.OtherCharges).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("other_charges");
            entity.Property(e => e.GrandTotal).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("grand_total");
            entity.Property(e => e.PaidAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("paid_amount");
            entity.Property(e => e.DueAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("due_amount");
            entity.Property(e => e.PaymentStatus).HasConversion<int>().HasColumnName("payment_status");
            entity.Property(e => e.PaymentMode).HasMaxLength(50).HasColumnName("payment_mode");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_invoices_tenant");

            entity.HasOne(d => d.Party).WithMany()
                .HasForeignKey(d => d.PartyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_invoices_party");
        });

        modelBuilder.Entity<InvoiceItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invoice_items_pkey");
            entity.ToTable("invoice_items");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.ShipmentNo).HasMaxLength(50).HasColumnName("shipment_no");
            entity.Property(e => e.Description).HasMaxLength(300).HasColumnName("description");
            entity.Property(e => e.Quantity).HasPrecision(12, 2).HasDefaultValue(1).HasColumnName("quantity");
            entity.Property(e => e.Rate).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("rate");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("amount");
            entity.Property(e => e.TaxRate).HasPrecision(6, 2).HasDefaultValue(0).HasColumnName("tax_rate");
            entity.Property(e => e.TaxAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("tax_amount");
            entity.Property(e => e.TotalAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_amount");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Invoice).WithMany(p => p.Items)
                .HasForeignKey(d => d.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_invoice_items_invoice");

            entity.HasOne(d => d.Shipment).WithMany()
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_invoice_items_shipment");
        });

        modelBuilder.Entity<Vehicle>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("vehicles_pkey");
            entity.ToTable("vehicles");

            entity.HasIndex(e => new { e.TenantId, e.VehicleNo }, "vehicles_tenant_vehicle_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.VehicleType).HasMaxLength(100).HasColumnName("vehicle_type");
            entity.Property(e => e.OwnerType).HasMaxLength(50).HasColumnName("owner_type");
            entity.Property(e => e.CapacityTons).HasPrecision(10, 2).HasDefaultValue(0).HasColumnName("capacity_tons");
            entity.Property(e => e.EngineNo).HasMaxLength(100).HasColumnName("engine_no");
            entity.Property(e => e.ChassisNo).HasMaxLength(100).HasColumnName("chassis_no");
            entity.Property(e => e.FitnessValidUntil).HasColumnName("fitness_valid_until");
            entity.Property(e => e.InsuranceValidUntil).HasColumnName("insurance_valid_until");
            entity.Property(e => e.PermitValidUntil).HasColumnName("permit_valid_until");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_vehicles_tenant");
        });

        modelBuilder.Entity<Driver>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("drivers_pkey");
            entity.ToTable("drivers");

            entity.HasIndex(e => new { e.TenantId, e.Mobile }, "drivers_tenant_mobile_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Name).HasMaxLength(150).HasColumnName("name");
            entity.Property(e => e.Mobile).HasMaxLength(20).HasColumnName("mobile");
            entity.Property(e => e.LicenseNo).HasMaxLength(50).HasColumnName("license_no");
            entity.Property(e => e.LicenseValidUntil).HasColumnName("license_valid_until");
            entity.Property(e => e.AadharNo).HasMaxLength(30).HasColumnName("aadhar_no");
            entity.Property(e => e.Address).HasMaxLength(300).HasColumnName("address");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_drivers_tenant");
        });

        modelBuilder.Entity<Location>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("locations_pkey");
            entity.ToTable("locations");

            entity.HasIndex(e => new { e.TenantId, e.Code }, "locations_tenant_code_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.Name).HasMaxLength(150).HasColumnName("name");
            entity.Property(e => e.City).HasMaxLength(100).HasColumnName("city");
            entity.Property(e => e.State).HasMaxLength(100).HasColumnName("state");
            entity.Property(e => e.Address).HasMaxLength(300).HasColumnName("address");
            entity.Property(e => e.Pincode).HasMaxLength(20).HasColumnName("pincode");
            entity.Property(e => e.ContactNumber).HasMaxLength(20).HasColumnName("contact_number");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_locations_tenant");
        });

        modelBuilder.Entity<Trip>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("trips_pkey");
            entity.ToTable("trips");

            entity.HasIndex(e => new { e.TenantId, e.TripNo }, "trips_tenant_trip_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.TripNo).HasMaxLength(50).HasColumnName("trip_no");
            entity.Property(e => e.TripDate).HasColumnName("trip_date");
            entity.Property(e => e.VehicleId).HasColumnName("vehicle_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.DriverId).HasColumnName("driver_id");
            entity.Property(e => e.DriverName).HasMaxLength(150).HasColumnName("driver_name");
            entity.Property(e => e.DriverMobile).HasMaxLength(20).HasColumnName("driver_mobile");
            entity.Property(e => e.OriginLocationId).HasColumnName("origin_location_id");
            entity.Property(e => e.OriginLocationName).HasMaxLength(150).HasColumnName("origin_location_name");
            entity.Property(e => e.DestinationLocationId).HasColumnName("destination_location_id");
            entity.Property(e => e.DestinationLocationName).HasMaxLength(150).HasColumnName("destination_location_name");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.DepartureTime).HasColumnType("timestamp without time zone").HasColumnName("departure_time");
            entity.Property(e => e.ArrivalTime).HasColumnType("timestamp without time zone").HasColumnName("arrival_time");
            entity.Property(e => e.StartOdometer).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("start_odometer");
            entity.Property(e => e.EndOdometer).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("end_odometer");
            entity.Property(e => e.SealNo).HasMaxLength(100).HasColumnName("seal_no");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.TotalWeightTons).HasPrecision(12, 3).HasDefaultValue(0).HasColumnName("total_weight_tons");
            entity.Property(e => e.TotalPackages).HasDefaultValue(0).HasColumnName("total_packages");
            entity.Property(e => e.TotalFreightRevenue).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_freight_revenue");
            entity.Property(e => e.DriverAdvanceCash).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("driver_advance_cash");
            entity.Property(e => e.DriverAdvanceFuel).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("driver_advance_fuel");
            entity.Property(e => e.TotalExpenses).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_expenses");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_trips_tenant");

            entity.HasOne(d => d.Vehicle).WithMany()
                .HasForeignKey(d => d.VehicleId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_trips_vehicle");

            entity.HasOne(d => d.Driver).WithMany()
                .HasForeignKey(d => d.DriverId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_trips_driver");

            entity.HasOne(d => d.OriginLocation).WithMany()
                .HasForeignKey(d => d.OriginLocationId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_trips_origin");

            entity.HasOne(d => d.DestinationLocation).WithMany()
                .HasForeignKey(d => d.DestinationLocationId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_trips_dest");
        });

        modelBuilder.Entity<TripShipment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("trip_shipments_pkey");
            entity.ToTable("trip_shipments");

            entity.HasIndex(e => new { e.TenantId, e.TripId, e.ShipmentId }, "trip_shipments_tenant_trip_shipment_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.TripId).HasColumnName("trip_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.ShipmentNo).HasMaxLength(50).HasColumnName("shipment_no");
            entity.Property(e => e.LoadedWeight).HasPrecision(12, 3).HasDefaultValue(0).HasColumnName("loaded_weight");
            entity.Property(e => e.LoadedPackages).HasDefaultValue(0).HasColumnName("loaded_packages");
            entity.Property(e => e.FreightAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("freight_amount");
            entity.Property(e => e.LoadedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("loaded_at");
            entity.Property(e => e.UnloadedAt).HasColumnType("timestamp without time zone").HasColumnName("unloaded_at");
            entity.Property(e => e.Remarks).HasMaxLength(300).HasColumnName("remarks");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Trip).WithMany(p => p.Shipments)
                .HasForeignKey(d => d.TripId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_trip_shipments_trip");

            entity.HasOne(d => d.Shipment).WithMany()
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_trip_shipments_shipment");
        });

        modelBuilder.Entity<TripExpense>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("trip_expenses_pkey");
            entity.ToTable("trip_expenses");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.TripId).HasColumnName("trip_id");
            entity.Property(e => e.ExpenseType).HasConversion<int>().HasColumnName("expense_type");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("amount");
            entity.Property(e => e.ReceiptNo).HasMaxLength(100).HasColumnName("receipt_no");
            entity.Property(e => e.PaymentMode).HasMaxLength(50).HasColumnName("payment_mode");
            entity.Property(e => e.PaidTo).HasMaxLength(150).HasColumnName("paid_to");
            entity.Property(e => e.Remarks).HasMaxLength(300).HasColumnName("remarks");
            entity.Property(e => e.ExpenseDate).HasColumnName("expense_date");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Trip).WithMany(p => p.Expenses)
                .HasForeignKey(d => d.TripId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_trip_expenses_trip");
        });

        // TASK-037: append-only trip settlements child table. Mirrors the Trip
        // mapping pattern immediately above. See ADR
        // .agent/specs/decisions/database-table-hierarchy.md.
        modelBuilder.Entity<TripSettlement>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("trip_settlements_pkey");
            entity.ToTable("trip_settlements");

            entity.HasIndex(e => new { e.TenantId, e.TripId }, "trip_settlements_tenant_trip_idx");
            entity.HasIndex(e => new { e.TenantId, e.SettlementNo }, "trip_settlements_tenant_settlement_no_key").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.SettlementDate }, "trip_settlements_settlement_date_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.TripId).HasColumnName("trip_id");
            entity.Property(e => e.SettlementNo).HasMaxLength(50).HasColumnName("settlement_no");
            entity.Property(e => e.SettlementDate).HasColumnName("settlement_date");
            entity.Property(e => e.EndOdometer).HasPrecision(12, 2).HasDefaultValue(0m).HasColumnName("end_odometer");
            entity.Property(e => e.TotalKilometers).HasPrecision(12, 2).HasDefaultValue(0m).HasColumnName("total_kilometers");
            entity.Property(e => e.DriverAdvanceCashSnapshot).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("driver_advance_cash_snapshot");
            entity.Property(e => e.DriverAdvanceFuelSnapshot).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("driver_advance_fuel_snapshot");
            entity.Property(e => e.CollectedToPayFreight).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("collected_to_pay_freight");
            entity.Property(e => e.TotalDriverAccountability).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("total_driver_accountability");
            entity.Property(e => e.TotalExpensesSnapshot).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("total_expenses_snapshot");
            entity.Property(e => e.NetDriverBalance).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("net_driver_balance");
            entity.Property(e => e.SettledAmount).HasPrecision(14, 2).HasDefaultValue(0m).HasColumnName("settled_amount");
            entity.Property(e => e.PaymentMode).HasMaxLength(30).HasDefaultValue("CASH").HasColumnName("payment_mode");
            entity.Property(e => e.PaymentReference).HasMaxLength(100).HasColumnName("payment_reference");
            entity.Property(e => e.SettlementRemarks).HasMaxLength(1000).HasColumnName("settlement_remarks");
            entity.Property(e => e.IsReversed).HasDefaultValue(false).HasColumnName("is_reversed");
            entity.Property(e => e.ReversedAt).HasColumnType("timestamp without time zone").HasColumnName("reversed_at");
            entity.Property(e => e.ReversedBy).HasColumnName("reversed_by");
            entity.Property(e => e.ReversalReason).HasMaxLength(500).HasColumnName("reversal_reason");
            entity.Property(e => e.SettledBy).HasColumnName("settled_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_trip_settlements_tenant");

            entity.HasOne(d => d.Trip).WithMany()
                .HasForeignKey(d => d.TripId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_trip_settlements_trip");
        });

        modelBuilder.Entity<Vendor>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("vendors_pkey");
            entity.ToTable("vendors");

            entity.HasIndex(e => new { e.TenantId, e.Name }, "vendors_tenant_name_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Name).HasMaxLength(150).HasColumnName("name");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.PanNo).HasMaxLength(20).HasColumnName("pan_no");
            entity.Property(e => e.GstNo).HasMaxLength(30).HasColumnName("gst_no");
            entity.Property(e => e.ContactPerson).HasMaxLength(100).HasColumnName("contact_person");
            entity.Property(e => e.Mobile).HasMaxLength(20).HasColumnName("mobile");
            entity.Property(e => e.Phone).HasMaxLength(30).HasColumnName("phone");
            entity.Property(e => e.Email).HasMaxLength(100).HasColumnName("email");
            entity.Property(e => e.Address).HasMaxLength(300).HasColumnName("address");
            entity.Property(e => e.City).HasMaxLength(100).HasColumnName("city");
            entity.Property(e => e.State).HasMaxLength(100).HasColumnName("state");
            entity.Property(e => e.TdsPercentage).HasPrecision(5, 2).HasDefaultValue(1.0m).HasColumnName("tds_percentage");
            entity.Property(e => e.BankName).HasMaxLength(100).HasColumnName("bank_name");
            entity.Property(e => e.AccountNumber).HasMaxLength(50).HasColumnName("account_number");
            entity.Property(e => e.IfscCode).HasMaxLength(20).HasColumnName("ifsc_code");
            entity.Property(e => e.AccountHolderName).HasMaxLength(150).HasColumnName("account_holder_name");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_vendors_tenant");
        });

        modelBuilder.Entity<LorryHireContract>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("lorry_hire_contracts_pkey");
            entity.ToTable("lorry_hire_contracts");

            entity.HasIndex(e => new { e.TenantId, e.ContractNo }, "lorry_hire_tenant_contract_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ContractNo).HasMaxLength(50).HasColumnName("contract_no");
            entity.Property(e => e.ContractDate).HasColumnName("contract_date");
            entity.Property(e => e.TripId).HasColumnName("trip_id");
            entity.Property(e => e.VendorId).HasColumnName("vendor_id");
            entity.Property(e => e.VendorName).HasMaxLength(150).HasColumnName("vendor_name");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.DriverName).HasMaxLength(150).HasColumnName("driver_name");
            entity.Property(e => e.DriverMobile).HasMaxLength(20).HasColumnName("driver_mobile");
            entity.Property(e => e.FromLocation).HasMaxLength(150).HasColumnName("from_location");
            entity.Property(e => e.ToLocation).HasMaxLength(150).HasColumnName("to_location");
            entity.Property(e => e.TotalHireAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("total_hire_amount");
            entity.Property(e => e.AdvanceCashPaid).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("advance_cash_paid");
            entity.Property(e => e.DieselAdvanceAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("diesel_advance_amount");
            entity.Property(e => e.TdsAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("tds_amount");
            entity.Property(e => e.OtherDeductions).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("other_deductions");
            entity.Property(e => e.BalancePayable).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("balance_payable");
            entity.Property(e => e.PaidBalanceAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("paid_balance_amount");
            entity.Property(e => e.PaymentStatus).HasMaxLength(50).HasDefaultValue("Unpaid").HasColumnName("payment_status");
            entity.Property(e => e.PaymentReference).HasMaxLength(100).HasColumnName("payment_reference");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_lorry_hire_tenant");

            entity.HasOne(d => d.Trip).WithMany()
                .HasForeignKey(d => d.TripId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_lorry_hire_trip");

            entity.HasOne(d => d.Vendor).WithMany()
                .HasForeignKey(d => d.VendorId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_lorry_hire_vendor");
        });

        modelBuilder.Entity<PodRecord>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("pod_records_pkey");
            entity.ToTable("pod_records");

            entity.HasIndex(e => new { e.TenantId, e.ShipmentId }, "pod_records_tenant_shipment_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.ShipmentNo).HasMaxLength(50).HasColumnName("shipment_no");
            entity.Property(e => e.DeliveryDate).HasColumnName("delivery_date");
            entity.Property(e => e.ReceiverName).HasMaxLength(150).HasColumnName("receiver_name");
            entity.Property(e => e.ReceiverMobile).HasMaxLength(20).HasColumnName("receiver_mobile");
            entity.Property(e => e.ReceiverAadharOrId).HasMaxLength(50).HasColumnName("receiver_id");
            entity.Property(e => e.DocumentUrl).HasMaxLength(500).HasColumnName("document_url");
            entity.Property(e => e.DocumentPath).HasMaxLength(500).HasColumnName("document_path");
            entity.Property(e => e.SignatureUrl).HasMaxLength(500).HasColumnName("signature_url");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.RejectionReason).HasMaxLength(300).HasColumnName("rejection_reason");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.VerifiedByUserId).HasColumnName("verified_by_user_id");
            entity.Property(e => e.VerifiedAt).HasColumnType("timestamp without time zone").HasColumnName("verified_at");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_pod_records_tenant");

            entity.HasOne(d => d.Shipment).WithMany()
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_pod_records_shipment");
        });

        modelBuilder.Entity<ShipmentPayment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("shipment_payments_pkey");
            entity.ToTable("shipment_payments");

            entity.HasIndex(e => new { e.TenantId, e.ShipmentId }, "shipment_payments_tenant_shipment_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasColumnName("amount");
            entity.Property(e => e.PaymentMode).HasMaxLength(50).HasColumnName("payment_mode");
            entity.Property(e => e.ReferenceNo).HasMaxLength(100).HasColumnName("reference_no");
            entity.Property(e => e.PaymentDate).HasColumnName("payment_date");
            entity.Property(e => e.Source).HasConversion<int>().HasColumnName("source");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.IsReversed).HasDefaultValue(false).HasColumnName("is_reversed");
            entity.Property(e => e.ReversedAt).HasColumnType("timestamp without time zone").HasColumnName("reversed_at");
            entity.Property(e => e.ReversedByUserId).HasColumnName("reversed_by_user_id");
            entity.Property(e => e.ReversalReason).HasMaxLength(300).HasColumnName("reversal_reason");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_shipment_payments_tenant");

            entity.HasOne(d => d.Shipment).WithMany()
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_shipment_payments_shipment");
        });

        // ─── Razorpay subscription billing (ADR razorpay-subscription-billing) ───

        modelBuilder.Entity<BillingCustomer>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("billing_customers_pkey");
            entity.ToTable("billing_customers");

            entity.HasIndex(e => e.TenantId, "billing_customers_tenant_uq").IsUnique();
            entity.HasIndex(e => e.RazorpayCustomerId, "billing_customers_rzp_customer_uq").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.RazorpayCustomerId).HasMaxLength(64).HasColumnName("razorpay_customer_id");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_billing_customers_tenant");
        });

        modelBuilder.Entity<BillingOrder>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("billing_orders_pkey");
            entity.ToTable("billing_orders");

            entity.HasIndex(e => e.RazorpayOrderId, "billing_orders_rzp_order_uq").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.Status }, "billing_orders_tenant_status_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.RazorpayOrderId).HasMaxLength(64).HasColumnName("razorpay_order_id");
            entity.Property(e => e.Purpose).HasConversion<int>().HasColumnName("purpose");
            entity.Property(e => e.TargetPlanId).HasColumnName("target_plan_id");
            entity.Property(e => e.CycleMonths).HasDefaultValue(1).HasColumnName("cycle_months");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasColumnName("amount");
            entity.Property(e => e.Currency).HasMaxLength(3).HasDefaultValue("INR").HasColumnName("currency");
            entity.Property(e => e.Receipt).HasMaxLength(64).HasColumnName("receipt");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.Notes).HasMaxLength(300).HasColumnName("notes");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_billing_orders_tenant");

            entity.HasOne(d => d.TargetPlan).WithMany()
                .HasForeignKey(d => d.TargetPlanId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_billing_orders_plan");
        });

        modelBuilder.Entity<BillingPayment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("billing_payments_pkey");
            entity.ToTable("billing_payments");

            entity.HasIndex(e => e.RazorpayPaymentId, "billing_payments_rzp_payment_uq").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.OrderId }, "billing_payments_tenant_order_idx");
            entity.HasIndex(e => e.RazorpayOrderId, "billing_payments_rzp_order_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.RazorpayPaymentId).HasMaxLength(64).HasColumnName("razorpay_payment_id");
            entity.Property(e => e.RazorpayOrderId).HasMaxLength(64).HasColumnName("razorpay_order_id");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasColumnName("amount");
            entity.Property(e => e.Currency).HasMaxLength(3).HasDefaultValue("INR").HasColumnName("currency");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.Method).HasMaxLength(30).HasColumnName("method");
            entity.Property(e => e.Fee).HasPrecision(14, 2).HasColumnName("fee");
            entity.Property(e => e.Tax).HasPrecision(14, 2).HasColumnName("tax");
            entity.Property(e => e.RazorpayEventId).HasMaxLength(80).HasColumnName("razorpay_event_id");
            entity.Property(e => e.CapturedAt).HasColumnType("timestamp without time zone").HasColumnName("captured_at");
            entity.Property(e => e.PeriodStart).HasColumnType("timestamp without time zone").HasColumnName("period_start");
            entity.Property(e => e.PeriodEnd).HasColumnType("timestamp without time zone").HasColumnName("period_end");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_billing_payments_tenant");

            entity.HasOne(d => d.Order).WithMany()
                .HasForeignKey(d => d.OrderId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_billing_payments_order");
        });

        modelBuilder.Entity<BillingRefund>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("billing_refunds_pkey");
            entity.ToTable("billing_refunds");

            entity.HasIndex(e => e.RazorpayRefundId, "billing_refunds_rzp_refund_uq").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.PaymentId }, "billing_refunds_tenant_payment_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.PaymentId).HasColumnName("payment_id");
            entity.Property(e => e.RazorpayRefundId).HasMaxLength(64).HasColumnName("razorpay_refund_id");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasColumnName("amount");
            entity.Property(e => e.Currency).HasMaxLength(3).HasDefaultValue("INR").HasColumnName("currency");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.Reason).HasMaxLength(300).HasColumnName("reason");
            entity.Property(e => e.RazorpayEventId).HasMaxLength(80).HasColumnName("razorpay_event_id");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_billing_refunds_tenant");

            entity.HasOne(d => d.Payment).WithMany()
                .HasForeignKey(d => d.PaymentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_billing_refunds_payment");
        });

        modelBuilder.Entity<WebhookEvent>(entity =>
        {
            // Platform-level (NOT tenant-scoped): no query filter — the webhook arrives anonymous.
            entity.HasKey(e => e.Id).HasName("webhook_events_pkey");
            entity.ToTable("webhook_events");

            entity.HasIndex(e => new { e.Provider, e.EventId }, "webhook_events_provider_event_uq").IsUnique();
            entity.HasIndex(e => e.ProcessingStatus, "webhook_events_status_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Provider).HasMaxLength(20).HasDefaultValue("razorpay").HasColumnName("provider");
            entity.Property(e => e.EventId).HasMaxLength(80).HasColumnName("event_id");
            entity.Property(e => e.EventType).HasMaxLength(60).HasColumnName("event_type");
            entity.Property(e => e.SignatureVerified).HasColumnName("signature_verified");
            entity.Property(e => e.ProcessingStatus).HasConversion<int>().HasColumnName("processing_status");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.RazorpayPaymentId).HasMaxLength(64).HasColumnName("razorpay_payment_id");
            entity.Property(e => e.RazorpayOrderId).HasMaxLength(64).HasColumnName("razorpay_order_id");
            entity.Property(e => e.PayloadJson).HasColumnType("text").HasColumnName("payload_json");
            entity.Property(e => e.Error).HasMaxLength(500).HasColumnName("error");
            entity.Property(e => e.ReceivedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("received_at");
            entity.Property(e => e.ProcessedAt).HasColumnType("timestamp without time zone").HasColumnName("processed_at");
        });

        modelBuilder.Entity<FreightRateCard>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("freight_rate_cards_pkey");
            entity.ToTable("freight_rate_cards");

            entity.HasIndex(e => new { e.TenantId, e.FromLocation, e.ToLocation, e.PartyId }, "rate_cards_tenant_route_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.PartyId).HasColumnName("party_id");
            entity.Property(e => e.PartyName).HasMaxLength(150).HasColumnName("party_name");
            entity.Property(e => e.FromLocation).HasMaxLength(150).HasColumnName("from_location");
            entity.Property(e => e.ToLocation).HasMaxLength(150).HasColumnName("to_location");
            entity.Property(e => e.CommodityType).HasMaxLength(100).HasColumnName("commodity_type");
            entity.Property(e => e.RateType).HasConversion<int>().HasColumnName("rate_type");
            entity.Property(e => e.BaseRate).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("base_rate");
            entity.Property(e => e.MinFreightAmount).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("min_freight_amount");
            entity.Property(e => e.HamaliRatePerKg).HasPrecision(10, 2).HasDefaultValue(0).HasColumnName("hamali_rate_per_kg");
            entity.Property(e => e.DoorDeliveryCharge).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("dd_charge");
            entity.Property(e => e.StationaryCharge).HasPrecision(10, 2).HasDefaultValue(0).HasColumnName("st_charge");
            entity.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_rate_cards_tenant");

            entity.HasOne(d => d.Party).WithMany()
                .HasForeignKey(d => d.PartyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_rate_cards_party");
        });

        modelBuilder.Entity<VehicleMaintenance>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("vehicle_maintenances_pkey");
            entity.ToTable("vehicle_maintenances");

            entity.HasIndex(e => new { e.TenantId, e.VehicleId }, "maintenance_tenant_vehicle_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.VehicleId).HasColumnName("vehicle_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.MaintenanceType).HasConversion<int>().HasColumnName("maintenance_type");
            entity.Property(e => e.Cost).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("cost");
            entity.Property(e => e.ServiceDate).HasColumnName("service_date");
            entity.Property(e => e.OdometerReading).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("odometer_reading");
            entity.Property(e => e.NextServiceDueKm).HasPrecision(12, 2).HasColumnName("next_service_due_km");
            entity.Property(e => e.NextServiceDueDate).HasColumnName("next_service_due_date");
            entity.Property(e => e.WorkshopName).HasMaxLength(150).HasColumnName("workshop_name");
            entity.Property(e => e.InvoiceNo).HasMaxLength(50).HasColumnName("invoice_no");
            entity.Property(e => e.Description).HasMaxLength(300).HasColumnName("description");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_maintenance_tenant");

            entity.HasOne(d => d.Vehicle).WithMany()
                .HasForeignKey(d => d.VehicleId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_maintenance_vehicle");
        });

        modelBuilder.Entity<Quotation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("quotations_pkey");
            entity.ToTable("quotations");

            entity.HasIndex(e => new { e.TenantId, e.QuoteNo }, "quotations_tenant_quoteno_idx");
            entity.HasIndex(e => new { e.TenantId, e.Status }, "quotations_tenant_status_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.QuoteNo).HasMaxLength(40).HasColumnName("quote_no");
            entity.Property(e => e.QuoteDate).HasColumnName("quote_date");
            entity.Property(e => e.ValidUntil).HasColumnName("valid_until");
            entity.Property(e => e.PartyId).HasColumnName("party_id");
            entity.Property(e => e.PartyName).HasMaxLength(150).HasColumnName("party_name");
            entity.Property(e => e.PartyMobile).HasMaxLength(20).HasColumnName("party_mobile");
            entity.Property(e => e.PartyGstNo).HasMaxLength(20).HasColumnName("party_gst_no");
            entity.Property(e => e.FromLocation).HasMaxLength(150).HasColumnName("from_location");
            entity.Property(e => e.ToLocation).HasMaxLength(150).HasColumnName("to_location");
            entity.Property(e => e.VehicleType).HasMaxLength(80).HasColumnName("vehicle_type");
            entity.Property(e => e.GoodsDescription).HasMaxLength(300).HasColumnName("goods_description");
            entity.Property(e => e.WeightKg).HasPrecision(12, 2).HasColumnName("weight_kg");
            entity.Property(e => e.RatePerUnit).HasPrecision(14, 2).HasColumnName("rate_per_unit");
            entity.Property(e => e.RateBasis).HasMaxLength(40).HasColumnName("rate_basis");
            entity.Property(e => e.EstimatedFreight).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("estimated_freight");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.ConvertedRef).HasMaxLength(60).HasColumnName("converted_ref");
            entity.Property(e => e.Terms).HasMaxLength(1000).HasColumnName("terms");
            entity.Property(e => e.Notes).HasMaxLength(1000).HasColumnName("notes");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_quotations_tenant");

            entity.HasOne(d => d.Party).WithMany()
                .HasForeignKey(d => d.PartyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_quotations_party");
        });

        modelBuilder.Entity<VendorRateContract>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("vendor_rate_contracts_pkey");
            entity.ToTable("vendor_rate_contracts");

            entity.HasIndex(e => new { e.TenantId, e.VendorId }, "vendor_rate_tenant_vendor_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.VendorId).HasColumnName("vendor_id");
            entity.Property(e => e.VendorName).HasMaxLength(150).HasColumnName("vendor_name");
            entity.Property(e => e.FromLocation).HasMaxLength(150).HasColumnName("from_location");
            entity.Property(e => e.ToLocation).HasMaxLength(150).HasColumnName("to_location");
            entity.Property(e => e.VehicleType).HasMaxLength(80).HasColumnName("vehicle_type");
            entity.Property(e => e.RateType).HasConversion<int>().HasColumnName("rate_type");
            entity.Property(e => e.HireRate).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("hire_rate");
            entity.Property(e => e.MinGuaranteeAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("min_guarantee_amount");
            entity.Property(e => e.LoadingCharge).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("loading_charge");
            entity.Property(e => e.UnloadingCharge).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("unloading_charge");
            entity.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_vendor_rate_tenant");

            entity.HasOne(d => d.Vendor).WithMany()
                .HasForeignKey(d => d.VendorId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_vendor_rate_vendor");
        });

        modelBuilder.Entity<Tyre>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tyres_pkey");
            entity.ToTable("tyres");

            entity.HasIndex(e => new { e.TenantId, e.SerialNo }, "tyres_tenant_serial_idx");
            entity.HasIndex(e => new { e.TenantId, e.Status }, "tyres_tenant_status_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.SerialNo).HasMaxLength(60).HasColumnName("serial_no");
            entity.Property(e => e.Brand).HasMaxLength(80).HasColumnName("brand");
            entity.Property(e => e.Size).HasMaxLength(40).HasColumnName("size");
            entity.Property(e => e.VehicleId).HasColumnName("vehicle_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.Position).HasMaxLength(40).HasColumnName("position");
            entity.Property(e => e.PurchaseDate).HasColumnName("purchase_date");
            entity.Property(e => e.PurchaseCost).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("purchase_cost");
            entity.Property(e => e.PurchaseOdometer).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("purchase_odometer");
            entity.Property(e => e.CurrentOdometer).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("current_odometer");
            entity.Property(e => e.RetreadCount).HasDefaultValue(0).HasColumnName("retread_count");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.DisposalDate).HasColumnName("disposal_date");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_tyres_tenant");

            entity.HasOne(d => d.Vehicle).WithMany()
                .HasForeignKey(d => d.VehicleId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_tyres_vehicle");
        });

        modelBuilder.Entity<SparePart>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("spare_parts_pkey");
            entity.ToTable("spare_parts");

            entity.HasIndex(e => new { e.TenantId, e.PartName }, "spare_parts_tenant_name_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.PartName).HasMaxLength(150).HasColumnName("part_name");
            entity.Property(e => e.PartNo).HasMaxLength(80).HasColumnName("part_no");
            entity.Property(e => e.Category).HasMaxLength(60).HasColumnName("category");
            entity.Property(e => e.Unit).HasMaxLength(20).HasColumnName("unit");
            entity.Property(e => e.StockQuantity).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("stock_quantity");
            entity.Property(e => e.ReorderLevel).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("reorder_level");
            entity.Property(e => e.UnitCost).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("unit_cost");
            entity.Property(e => e.StoreLocation).HasMaxLength(120).HasColumnName("store_location");
            entity.Property(e => e.Supplier).HasMaxLength(150).HasColumnName("supplier");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_spare_parts_tenant");
        });

        modelBuilder.Entity<VehicleLoan>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("vehicle_loans_pkey");
            entity.ToTable("vehicle_loans");

            entity.HasIndex(e => new { e.TenantId, e.VehicleId }, "vehicle_loans_tenant_vehicle_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.VehicleId).HasColumnName("vehicle_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.Lender).HasMaxLength(150).HasColumnName("lender");
            entity.Property(e => e.LoanAccountNo).HasMaxLength(60).HasColumnName("loan_account_no");
            entity.Property(e => e.PrincipalAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("principal_amount");
            entity.Property(e => e.EmiAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("emi_amount");
            entity.Property(e => e.TenureMonths).HasDefaultValue(0).HasColumnName("tenure_months");
            entity.Property(e => e.EmisPaid).HasDefaultValue(0).HasColumnName("emis_paid");
            entity.Property(e => e.InterestRate).HasPrecision(6, 2).HasDefaultValue(0).HasColumnName("interest_rate");
            entity.Property(e => e.LoanStartDate).HasColumnName("loan_start_date");
            entity.Property(e => e.NextDueDate).HasColumnName("next_due_date");
            entity.Property(e => e.IsClosed).HasDefaultValue(false).HasColumnName("is_closed");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_vehicle_loans_tenant");

            entity.HasOne(d => d.Vehicle).WithMany()
                .HasForeignKey(d => d.VehicleId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_vehicle_loans_vehicle");
        });

        modelBuilder.Entity<EmptyTripLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("empty_trip_logs_pkey");
            entity.ToTable("empty_trip_logs");

            entity.HasIndex(e => new { e.TenantId, e.TripDate }, "empty_trip_logs_tenant_date_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.VehicleId).HasColumnName("vehicle_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.DriverName).HasMaxLength(150).HasColumnName("driver_name");
            entity.Property(e => e.FromLocation).HasMaxLength(150).HasColumnName("from_location");
            entity.Property(e => e.ToLocation).HasMaxLength(150).HasColumnName("to_location");
            entity.Property(e => e.TripDate).HasColumnName("trip_date");
            entity.Property(e => e.DistanceKm).HasPrecision(12, 2).HasDefaultValue(0).HasColumnName("distance_km");
            entity.Property(e => e.FuelCost).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("fuel_cost");
            entity.Property(e => e.Reason).HasMaxLength(80).HasColumnName("reason");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_empty_trip_logs_tenant");

            entity.HasOne(d => d.Vehicle).WithMany()
                .HasForeignKey(d => d.VehicleId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_empty_trip_logs_vehicle");
        });

        modelBuilder.Entity<DriverLedgerEntry>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("driver_ledger_entries_pkey");
            entity.ToTable("driver_ledger_entries");

            entity.HasIndex(e => new { e.TenantId, e.DriverName }, "driver_ledger_tenant_driver_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.DriverId).HasColumnName("driver_id");
            entity.Property(e => e.DriverName).HasMaxLength(150).HasColumnName("driver_name");
            entity.Property(e => e.EntryDate).HasColumnName("entry_date");
            entity.Property(e => e.IsAdvance).HasDefaultValue(true).HasColumnName("is_advance");
            entity.Property(e => e.Amount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("amount");
            entity.Property(e => e.Reason).HasMaxLength(120).HasColumnName("reason");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_driver_ledger_tenant");

            entity.HasOne(d => d.Driver).WithMany()
                .HasForeignKey(d => d.DriverId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_driver_ledger_driver");
        });

        modelBuilder.Entity<VehicleInsuranceClaim>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("vehicle_insurance_claims_pkey");
            entity.ToTable("vehicle_insurance_claims");

            entity.HasIndex(e => new { e.TenantId, e.Status }, "vehicle_insurance_claims_tenant_status_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.VehicleId).HasColumnName("vehicle_id");
            entity.Property(e => e.VehicleNo).HasMaxLength(50).HasColumnName("vehicle_no");
            entity.Property(e => e.ClaimNo).HasMaxLength(60).HasColumnName("claim_no");
            entity.Property(e => e.InsurerName).HasMaxLength(150).HasColumnName("insurer_name");
            entity.Property(e => e.PolicyNo).HasMaxLength(80).HasColumnName("policy_no");
            entity.Property(e => e.ClaimType).HasMaxLength(60).HasColumnName("claim_type");
            entity.Property(e => e.IncidentDate).HasColumnName("incident_date");
            entity.Property(e => e.ClaimDate).HasColumnName("claim_date");
            entity.Property(e => e.ClaimAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("claim_amount");
            entity.Property(e => e.ApprovedAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("approved_amount");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.SurveyorName).HasMaxLength(150).HasColumnName("surveyor_name");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_vehicle_insurance_claims_tenant");

            entity.HasOne(d => d.Vehicle).WithMany()
                .HasForeignKey(d => d.VehicleId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_vehicle_insurance_claims_vehicle");
        });

        modelBuilder.Entity<CargoClaim>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("cargo_claims_pkey");
            entity.ToTable("cargo_claims");

            entity.HasIndex(e => new { e.TenantId, e.ClaimNo }, "claims_tenant_claim_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ClaimNo).HasMaxLength(50).HasColumnName("claim_no");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.ShipmentNo).HasMaxLength(50).HasColumnName("shipment_no");
            entity.Property(e => e.PartyId).HasColumnName("party_id");
            entity.Property(e => e.PartyName).HasMaxLength(150).HasColumnName("party_name");
            entity.Property(e => e.ClaimType).HasConversion<int>().HasColumnName("claim_type");
            entity.Property(e => e.ClaimAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("claim_amount");
            entity.Property(e => e.SettledAmount).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("settled_amount");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.ClaimDate).HasColumnName("claim_date");
            entity.Property(e => e.SettledDate).HasColumnName("settled_date");
            entity.Property(e => e.Description).HasMaxLength(500).HasColumnName("description");
            entity.Property(e => e.InvestigationNotes).HasMaxLength(1000).HasColumnName("investigation_notes");
            entity.Property(e => e.SettlementRemarks).HasMaxLength(500).HasColumnName("settlement_remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_claims_tenant");

            entity.HasOne(d => d.Shipment).WithMany()
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_claims_shipment");

            entity.HasOne(d => d.Party).WithMany()
                .HasForeignKey(d => d.PartyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_claims_party");
        });

        modelBuilder.Entity<TenantSetting>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tenant_settings_pkey");
            entity.ToTable("tenant_settings");
            entity.HasIndex(e => e.TenantId, "uq_tenant_settings_tenant_id").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.GeneralJson).HasColumnType("text").HasColumnName("general_json");
            entity.Property(e => e.BillingAndTaxJson).HasColumnType("text").HasColumnName("billing_and_tax_json");
            entity.Property(e => e.DocumentSequencesJson).HasColumnType("text").HasColumnName("document_sequences_json");
            entity.Property(e => e.OperationalWorkflowsJson).HasColumnType("text").HasColumnName("operational_workflows_json");
            entity.Property(e => e.FeatureFlagsJson).HasColumnType("text").HasColumnName("feature_flags_json");
            entity.Property(e => e.IntegrationsJson).HasColumnType("text").HasColumnName("integrations_json");
            // TASK-044 Phase 3: menu_entitlements_json column was dropped; mapping removed.
            entity.Property(e => e.CustomSettingsJson).HasColumnType("text").HasColumnName("custom_settings_json");
            entity.Property(e => e.DocumentPath).HasMaxLength(500).HasColumnName("document_path");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_tenant_settings_tenant");
        });

        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("subscription_plans_pkey");
            entity.ToTable("subscription_plans");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Name).HasMaxLength(100).HasColumnName("name");
            entity.Property(e => e.Tier).HasMaxLength(50).HasColumnName("tier");
            entity.Property(e => e.Description).HasMaxLength(500).HasColumnName("description");
            entity.Property(e => e.MaxVehicles).HasColumnName("max_vehicles");
            entity.Property(e => e.MaxUsers).HasColumnName("max_users");
            entity.Property(e => e.MaxMonthlyShipments).HasColumnName("max_monthly_shipments");
            entity.Property(e => e.StorageLimitMB).HasColumnName("storage_limit_mb");
            entity.Property(e => e.MonthlyPrice).HasPrecision(14, 2).HasColumnName("monthly_price");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
        });

        modelBuilder.Entity<SubscriptionPlanCycle>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("subscription_plan_cycles_pkey");
            entity.ToTable("subscription_plan_cycles");

            // One price per (plan, duration): checkout resolves the amount through this key, so a
            // duplicate row would make the charge ambiguous.
            entity.HasIndex(e => new { e.SubscriptionPlanId, e.Months }, "subscription_plan_cycles_plan_months_uq").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.SubscriptionPlanId).HasColumnName("subscription_plan_id");
            entity.Property(e => e.Months).HasColumnName("months");
            entity.Property(e => e.Price).HasPrecision(14, 2).HasColumnName("price");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.DisplayOrder).HasDefaultValue(0).HasColumnName("display_order");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasOne(d => d.SubscriptionPlan).WithMany(p => p.Cycles)
                .HasForeignKey(d => d.SubscriptionPlanId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_subscription_plan_cycles_plan");
        });

        modelBuilder.Entity<TenantSubscription>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tenant_subscriptions_pkey");
            entity.ToTable("tenant_subscriptions");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.SubscriptionPlanId).HasColumnName("subscription_plan_id");
            entity.Property(e => e.Status).HasMaxLength(50).HasDefaultValue("Active").HasColumnName("status");
            entity.Property(e => e.StartedAt).HasColumnType("timestamp without time zone").HasColumnName("started_at");
            entity.Property(e => e.ExpiresAt).HasColumnType("timestamp without time zone").HasColumnName("expires_at");
            entity.Property(e => e.IsAutoRenew).HasDefaultValue(true).HasColumnName("is_auto_renew");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_tenant_subscriptions_tenant");

            entity.HasOne(d => d.SubscriptionPlan).WithMany(p => p.TenantSubscriptions)
                .HasForeignKey(d => d.SubscriptionPlanId)
                .HasConstraintName("fk_tenant_subscriptions_plan");
        });

        modelBuilder.Entity<ConsignmentInvoiceReference>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("consignment_invoice_references_pkey");
            entity.ToTable("consignment_invoice_references");

            entity.HasIndex(e => new { e.TenantId, e.ShipmentId, e.CustomerInvoiceNo }, "consignment_invoices_tenant_shipment_inv_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.CustomerInvoiceNo).HasMaxLength(50).HasColumnName("customer_invoice_no");
            entity.Property(e => e.CustomerInvoiceDate).HasColumnName("customer_invoice_date");
            entity.Property(e => e.DeclaredGoodsValue).HasPrecision(14, 2).HasDefaultValue(0).HasColumnName("declared_goods_value");
            entity.Property(e => e.EwayBillNo).HasMaxLength(50).HasColumnName("eway_bill_no");
            entity.Property(e => e.EwayBillDate).HasColumnName("eway_bill_date");
            entity.Property(e => e.EwayBillValidUpto).HasColumnType("timestamp without time zone").HasColumnName("eway_bill_valid_upto");
            entity.Property(e => e.DocumentType).HasMaxLength(50).HasColumnName("document_type");
            entity.Property(e => e.PackageCount).HasColumnName("package_count");
            entity.Property(e => e.WeightKg).HasPrecision(12, 3).HasColumnName("weight_kg");
            entity.Property(e => e.CommodityDescription).HasMaxLength(250).HasColumnName("commodity_description");
            entity.Property(e => e.PrivateMarka).HasMaxLength(100).HasColumnName("private_marka");
            entity.Property(e => e.DocumentUrl).HasColumnName("document_url");
            entity.Property(e => e.DocumentPath).HasMaxLength(500).HasColumnName("document_path");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_consignment_invoices_tenant");

            entity.HasOne(d => d.Shipment).WithMany(p => p.InvoiceReferences)
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_consignment_invoices_shipment");

            entity.HasOne(d => d.CreatedByNavigation).WithMany()
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_consignment_invoices_created_by");
        });

        modelBuilder.Entity<Manifest>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("manifests_pkey");
            entity.ToTable("manifests");

            entity.HasIndex(e => new { e.TenantId, e.ManifestNo }, "manifests_tenant_manifest_no_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ManifestNo).HasMaxLength(50).HasColumnName("manifest_no");
            entity.Property(e => e.ManifestDate).HasColumnName("manifest_date");
            entity.Property(e => e.OriginHubId).HasColumnName("origin_hub_id");
            entity.Property(e => e.DestinationHubId).HasColumnName("destination_hub_id");
            entity.Property(e => e.TripId).HasColumnName("trip_id");
            entity.Property(e => e.ConsolidatedEwayBillNo).HasMaxLength(50).HasColumnName("consolidated_eway_bill_no");
            entity.Property(e => e.ConsolidatedEwayBillDate).HasColumnType("timestamp without time zone").HasColumnName("consolidated_eway_bill_date");
            entity.Property(e => e.SealNo).HasMaxLength(100).HasColumnName("seal_no");
            entity.Property(e => e.LoadingSupervisorName).HasMaxLength(150).HasColumnName("loading_supervisor_name");
            entity.Property(e => e.Remarks).HasMaxLength(500).HasColumnName("remarks");
            entity.Property(e => e.Status).HasConversion<int>().HasColumnName("status");
            entity.Property(e => e.TotalConsignments).HasDefaultValue(0).HasColumnName("total_consignments");
            entity.Property(e => e.TotalPackages).HasDefaultValue(0).HasColumnName("total_packages");
            entity.Property(e => e.TotalWeightKg).HasPrecision(12, 3).HasDefaultValue(0).HasColumnName("total_weight_kg");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnType("timestamp without time zone").HasColumnName("updated_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_manifests_tenant");

            entity.HasOne(d => d.OriginHub).WithMany()
                .HasForeignKey(d => d.OriginHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_manifests_origin_hub");

            entity.HasOne(d => d.DestinationHub).WithMany()
                .HasForeignKey(d => d.DestinationHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_manifests_dest_hub");

            entity.HasOne(d => d.Trip).WithMany(p => p.Manifests)
                .HasForeignKey(d => d.TripId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_manifests_trip");

            entity.HasOne(d => d.CreatedByNavigation).WithMany()
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_manifests_created_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany()
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_manifests_updated_by");
        });

        modelBuilder.Entity<ManifestItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("manifest_items_pkey");
            entity.ToTable("manifest_items");

            entity.HasIndex(e => new { e.TenantId, e.ManifestId, e.ShipmentId }, "manifest_items_tenant_manifest_shipment_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.ManifestId).HasColumnName("manifest_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.TargetDestinationHubId).HasColumnName("target_destination_hub_id");
            entity.Property(e => e.LoadedPackages).HasDefaultValue(0).HasColumnName("loaded_packages");
            entity.Property(e => e.LoadedWeightKg).HasPrecision(12, 3).HasDefaultValue(0).HasColumnName("loaded_weight_kg");
            entity.Property(e => e.UnloadingStatus).HasConversion<int>().HasColumnName("unloading_status");
            entity.Property(e => e.ReceivedPackages).HasColumnName("received_packages");
            entity.Property(e => e.ShortagePackages).HasColumnName("shortage_packages");
            entity.Property(e => e.DamagedPackages).HasColumnName("damaged_packages");
            entity.Property(e => e.UnloadedAtHubId).HasColumnName("unloaded_at_hub_id");
            entity.Property(e => e.UnloadedDate).HasColumnType("timestamp without time zone").HasColumnName("unloaded_date");
            entity.Property(e => e.DiscrepancyRemarks).HasMaxLength(500).HasColumnName("discrepancy_remarks");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_manifest_items_tenant");

            entity.HasOne(d => d.Manifest).WithMany(p => p.Items)
                .HasForeignKey(d => d.ManifestId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_manifest_items_manifest");

            entity.HasOne(d => d.Shipment).WithMany(p => p.ManifestItems)
                .HasForeignKey(d => d.ShipmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_manifest_items_shipment");

            entity.HasOne(d => d.TargetDestinationHub).WithMany()
                .HasForeignKey(d => d.TargetDestinationHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_manifest_items_target_hub");

            entity.HasOne(d => d.UnloadedAtHub).WithMany()
                .HasForeignKey(d => d.UnloadedAtHubId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_manifest_items_unloaded_hub");
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("audit_logs_pkey");
            entity.ToTable("audit_logs");

            entity.HasIndex(e => new { e.TenantId, e.CreatedAt }, "audit_logs_tenant_created_at_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.Username).HasMaxLength(100).HasColumnName("username");
            entity.Property(e => e.Action).HasMaxLength(100).HasColumnName("action");
            entity.Property(e => e.Success).HasDefaultValue(true).HasColumnName("success");
            entity.Property(e => e.EntityType).HasMaxLength(100).HasColumnName("entity_type");
            entity.Property(e => e.EntityId).HasMaxLength(100).HasColumnName("entity_id");
            entity.Property(e => e.Details).HasMaxLength(1000).HasColumnName("details");
            entity.Property(e => e.IpAddress).HasMaxLength(64).HasColumnName("ip_address");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            entity.HasQueryFilter(e => _tenantContext == null || !_tenantContext.HasTenant || e.TenantId == _tenantContext.CurrentTenantId);

            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_audit_logs_tenant");

            entity.HasOne(d => d.User).WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_audit_logs_user");
        });

        modelBuilder.Entity<VerificationCode>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("verification_codes_pkey");
            entity.ToTable("verification_codes");

            entity.HasIndex(e => new { e.Username, e.Purpose, e.CreatedAt }, "verification_codes_username_purpose_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Username).HasMaxLength(50).HasColumnName("username");
            entity.Property(e => e.Purpose).HasMaxLength(50).HasColumnName("purpose");
            entity.Property(e => e.CodeHash).HasMaxLength(255).HasColumnName("code_hash");
            entity.Property(e => e.ExpiresAt).HasColumnType("timestamp without time zone").HasColumnName("expires_at");
            entity.Property(e => e.ConsumedAt).HasColumnType("timestamp without time zone").HasColumnName("consumed_at");
            entity.Property(e => e.AttemptCount).HasDefaultValue(0).HasColumnName("attempt_count");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");

            // Intentionally NOT tenant-scoped — used pre-authentication, keyed by globally-unique username.
        });

        modelBuilder.Entity<Invitation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invitations_pkey");
            entity.ToTable("invitations");

            entity.HasIndex(e => e.Token, "invitations_token_key").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.Email }, "invitations_tenant_email_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasDefaultValue(TenantConstants.DefaultTenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Email).HasMaxLength(150).HasColumnName("email");
            entity.Property(e => e.Role).HasMaxLength(50).HasColumnName("role");
            entity.Property(e => e.AssignedFeaturesJson).HasColumnName("assigned_features_json");
            entity.Property(e => e.Token).HasMaxLength(128).HasColumnName("token");
            entity.Property(e => e.Status).HasMaxLength(20).HasDefaultValue("Pending").HasColumnName("status");
            entity.Property(e => e.ExpiresAt).HasColumnType("timestamp without time zone").HasColumnName("expires_at");
            entity.Property(e => e.InvitedByUserId).HasColumnName("invited_by_user_id");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.AcceptedAt).HasColumnType("timestamp without time zone").HasColumnName("accepted_at");

            // NOT filtered by tenant query filter for the accept flow (looked up by token pre-auth);
            // admin-side listing filters by tenant explicitly in the service.
            entity.HasOne(d => d.Tenant).WithMany()
                .HasForeignKey(d => d.TenantId)
                .HasConstraintName("fk_invitations_tenant");
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("refresh_tokens_pkey");
            entity.ToTable("refresh_tokens");

            entity.HasIndex(e => e.TokenHash, "refresh_tokens_token_hash_key").IsUnique();
            entity.HasIndex(e => e.UserId, "refresh_tokens_user_id_idx");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.TokenHash).HasMaxLength(64).HasColumnName("token_hash");
            entity.Property(e => e.ExpiresAt).HasColumnType("timestamp without time zone").HasColumnName("expires_at");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnType("timestamp without time zone").HasColumnName("created_at");
            entity.Property(e => e.RevokedAt).HasColumnType("timestamp without time zone").HasColumnName("revoked_at");
            entity.Property(e => e.ReplacedByHash).HasMaxLength(64).HasColumnName("replaced_by_hash");

            entity.Ignore(e => e.IsActive);

            entity.HasOne(d => d.User).WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_refresh_tokens_user");
        });

        OnModelCreatingPartial(modelBuilder);
        ConfigureMenuModel(modelBuilder);
        ConfigureRbacModel(modelBuilder);
        ConfigureAccountingModel(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
