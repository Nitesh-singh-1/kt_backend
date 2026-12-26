namespace KTransport.API.Common
{
    /// <summary>
    /// TASK-041 Phase 1 seed, reconciled to canonical form by TASK-043 Phase 2.
    /// 39 rows (37 after trips.all collapsed into the clickable trips parent;
    /// +1 system.roles; +1 system.audit_logs). Row keys and permission_key values match the permissions
    /// catalog (SeedPermissionsCatalog). Tests reference this list so they
    /// stay in sync with the live DB after both seed + reconcile migrations.
    /// </summary>
    public static class MenuCatalogSeedData
    {
        public record Row(
            string Key,
            string? ParentKey,
            string Title,
            string? Path,
            string? Icon,
            string? PermissionKey,
            string? Badge,
            int DisplayOrder,
            string? VisibilityRule);

        public static readonly Row[] Rows =
        {
            // ---- Top-level items (parent_key = NULL) ----
            // NOTE: top-level titles are kept identical to the owning module's
            // name (modules.name) so the platform-admin provisioning UI, the
            // entitlement-ceiling view, and the tenant sidebar all read the same.
            // The two settlement modules are provisioned independently in
            // tenant_modules, so each owns a TOP-LEVEL row (never nested under
            // another module — nesting buried them and orphaned them when the
            // parent module was not entitled). See migration
            // 20261108120000_PromoteSettlementMenusAndAlignTitles.
            new("dashboard",          null, "Dashboard",            "/dashboard",           "home",        "dashboard.view",           null,    0, null),
            new("analytics",          null, "Analytics",            "/analytics",           "barChart",    "analytics.view",           null,    1, null),
            new("consignments",       null, "Bilty / Consignments", null,                   "package",     "consignments.module",      null,    2, null),
            new("quotations",         null, "Quotations",           "/quotations",          "fileText",    "quotations.view",          null,    3, null),
            new("trips",              null, "Trips & Manifests",    "/trips",               "truck",       "trips.view",               null,    4, null),
            new("trip_settlement",    null, "Trip Settlement",      "/trip-settlement",     "dollarSign",  "trip_settlement.view",     null,    5, null),
            new("pod",                null, "Proof of Delivery",    "/pod",                 "fileText",    "pod.view",                 null,    6, null),
            new("delivery_settlement",null, "Delivery Settlement",  "/delivery-settlement", "checkCircle", "delivery_settlement.view", null,    7, null),
            new("billing",            null, "Billing & Invoicing",  null,                   "fileText",    "billing.view",             null,    8, null),
            new("master_data",        null, "Master Data",          null,                   "cog",         "masterdata.module",        null,    9, null),
            new("vendors",            null, "Vendors & Lorry Hire", "/vendors",             "truck",       "vendors.view",             null,   10, null),
            new("claims",             null, "Claims",               "/claims",              "info",        "claims.view",              null,   11, null),
            new("reports",            null, "Reports",              "/reports",             "barChart",    "reports.view",             null,   12, "report_entitlement"),
            new("tracking",           null, "Live Tracking",        "/tracking",            "info",        "tracking.view",            null,   13, null),
            new("clients",            null, "Clients & Tenants",    "/clients",             "lock",        "saas.tenants.manage",      "SaaS", 15, null),
            new("system",             null, "System",               null,                   "settings",    null,                       null,   16, null),

            // ---- consignments children ----
            new("consignments.create",   "consignments", "New Bilty (GR Booking)",    "/shipments/create",    "package",     "consignments.create",       null, 0, null),
            new("consignments.all",      "consignments", "All Bilties (GR Registry)", "/shipments",           "fileText",    "consignments.view",         null, 1, null),

            // ---- trips children ----
            new("trips.challan",    "trips", "Truck Challan",    "/trips",           "truck",      "trips.view",             null, 0, null),
            new("empty_trips",      "trips", "Empty Trip Log",   "/empty-trips",     "truck",      "trips.view",             null, 1, null),

            // ---- billing children ----
            new("billing.bill_book", "billing", "Bill Book (Consolidated)", "/bill-book", "fileText", "billing.view", "Freight Bill", 0, null),
            new("billing.invoices",  "billing", "Freight Invoices",         "/billing",   "fileText", "billing.view", null,           1, null),
            new("billing.receipts",  "billing", "Money Receipts (MR)",      "/receipts",  "fileText", "billing.view", "Paid MR",      2, null),

            // ---- master_data children ----
            new("master_data.parties",        "master_data", "Party Directory",          "/customers",        "fileText", "master_data.parties.view",         null, 0, null),
            new("master_data.fleet",          "master_data", "Fleet & Stations",         "/fleet",            "truck",    "master_data.fleet.view",           null, 1, null),
            new("master_data.compliance",     "master_data", "Fleet Compliance",         "/fleet/compliance", "info",     "master_data.compliance.view",      null, 2, null),
            new("master_data.tyres",          "master_data", "Tyre Management",          "/tyres",            "truck",    "master_data.tyres.view",           null, 3, null),
            new("master_data.spares",         "master_data", "Spare Parts Stock",        "/spare-parts",      "cog",      "master_data.spares.view",          null, 4, null),
            new("master_data.loans",          "master_data", "Vehicle EMI / Loans",      "/vehicle-loans",    "barChart", "master_data.loans.view",           null, 5, null),
            new("master_data.driver_ledger",  "master_data", "Driver Ledger",            "/driver-ledger",    "users",    "master_data.driver_ledger.view",   null, 6, null),
            new("master_data.vehicle_claims", "master_data", "Vehicle Insurance Claims", "/vehicle-claims",   "info",     "master_data.vehicle_claims.view",  null, 7, null),
            new("master_data.rates",          "master_data", "Rate Contracts",           "/rates",            "fileText", "master_data.rates.view",           null, 8, null),
            new("master_data.vendor_rates",   "master_data", "Vendor Hire Rates",        "/vendor-rates",     "truck",    "master_data.vendor_rates.view",    null, 9, null),

            // ---- system children ----
            new("system.users",           "system", "Manage Users & Access", "/users",           "users",    "users.manage",        null, 0, null),
            new("system.roles",           "system", "Roles & Permissions",   "/roles",           "shield",   "system.users.view",   null, 1, null),
            new("system.settings",        "system", "SaaS Configuration",    "/settings",        "settings", "settings.manage",     null, 2, null),
            new("system.onboard",         "system", "Tenant Onboarding",     "/onboard",         "info",     "tenant.onboard",      null, 3, null),
            new("system.forgot_password", "system", "Forgot Password",       "/forgot-password", "lock",     "auth.password_reset", null, 4, null),
            new("system.audit_logs",      "system", "Audit Log",             "/audit-logs",      "shield",   "system.users.view",   null, 5, null),
            new("system.gst_registrations","system", "GST Registrations",     "/settings/gst-registrations", "fileText", "settings.manage",  null, 6, null),
            new("system.subscription",    "system", "Subscription & Billing", "/subscription",    "cog",      "billing.subscription.manage", null, 7, null),

            // ---- accounting (paid add-on module; hidden until enabled in tenant_modules) ----
            new("accounting",                  null,         "Accounting & Finance", null,                            "dollarSign", "accounting.view",          null, 14, null),
            new("accounting.chart_of_accounts","accounting", "Chart of Accounts",    "/accounting/chart-of-accounts", "book",       "accounting.accounts.view", null, 0,  null),
            new("accounting.vouchers",         "accounting", "Vouchers",             "/accounting/vouchers",          "fileText",   "accounting.vouchers.view", null, 1,  null),
            new("accounting.day_book",         "accounting", "Day Book",             "/accounting/day-book",          "calendar",   "accounting.reports.view",  null, 2,  null),
            new("accounting.ledger",           "accounting", "Account Ledger",       "/accounting/ledger",            "fileText",   "accounting.reports.view",  null, 3,  null),
            new("accounting.trial_balance",    "accounting", "Trial Balance",        "/accounting/trial-balance",     "barChart",   "accounting.reports.view",  null, 4,  null),
            new("accounting.periods",          "accounting", "Financial Years",      "/accounting/periods",           "calendar",   "accounting.periods.view",  null, 5,  null),
            new("accounting.opening_balances", "accounting", "Opening Balances",     "/accounting/opening-balances",  "wallet",     "accounting.accounts.view", null, 6,  null),

            // ---- accounting Phase 2 (auto-posting) ----
            new("accounting.auto_posting",     "accounting", "Auto-Posting",         "/accounting/auto-posting",      "zap",        "accounting.autoposting.view", null, 7, null),
            new("accounting.reconciliation",   "accounting", "Reconciliation",       "/accounting/reconciliation",    "checkCircle","accounting.reports.view",     null, 8, null),
        };
    }
}
