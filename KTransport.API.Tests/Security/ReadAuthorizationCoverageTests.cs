using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KTransport.API.Authorization;
using KTransport.API.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace KTransport.API.Tests.Security;

/// <summary>
/// The read-side counterpart to <see cref="ControllerAuthorizationCoverageTests"/>.
///
/// That test guards mutations only, which left every GET behind a bare class-level
/// [Authorize] — so ANY authenticated user of a tenant, including one with no permissions at
/// all, could read the tenant's data. For a multi-tenant SaaS the read side is the bigger
/// exposure: invoices, ledgers and analytics are the crown jewels, and a stolen or
/// self-registered low-privilege account reaches all of them.
///
/// This test inventories GET actions that carry no authorization decision and fails if any is
/// outside the allowlist below. The allowlist is explicit so each exemption is auditable.
/// </summary>
public class ReadAuthorizationCoverageTests
{
    private static readonly Assembly ApiAssembly = typeof(ShipmentController).Assembly;

    /// <summary>
    /// Reads that are correctly gated by [Authorize] alone because they expose only the
    /// CALLER's own identity/context, or data the caller must have to render any screen at all.
    /// Format: "Controller.Method".
    /// </summary>
    private static readonly HashSet<string> SelfServiceReadAllowlist = new(StringComparer.Ordinal)
    {
        // Who am I / what may I see — needed before any permission is known.
        "AuthController.GetMyProfile",
        "AuthController.ValidateToken",
        "NavigationController.GetMenu",
        "NavigationController.GetPermissions",
        "ConfigurationController.GetMyConfig",
        "ConfigurationController.GetTenantConfig",
        "BrandingController.GetBranding",
        "EntitlementsAdminController.GetMyEntitlements",
        // The caller's own subscription + plan usage: every tenant user sees the plan banner.
        "BillingController.GetSubscription",
        "TenantController.GetMyUsage",
        // Reference/catalog lookups with no tenant business data in them.
        "ConfigurationController.GetCurrencies",
        "ConfigurationController.GetTimezones",

        // Returns only the caller's own user record, read from their own JWT identity.
        "AuthController.GetCurrentUser",

        // Enforces isolation in the method body rather than by attribute: it resolves the
        // caller's tenant folder and 404s any object key outside it, so a permission key would
        // add nothing. Documents are referenced by unguessable keys the tenant already holds.
        "FilesController.Get",

        // Branches on IFeatureAuthorizationService.IsPlatformAdmin(User) in the body: the
        // platform operator sees every tenant, everyone else sees only their own.
        "NavigationController.GetAllTenants",
    };

    private static bool IsRead(MethodInfo method)
        => method.GetCustomAttributes().Any(a => a is HttpGetAttribute);

    private static bool HasAuthorizationDecision(MethodInfo method)
    {
        bool Has<T>(MemberInfo m) where T : Attribute => m.GetCustomAttributes(typeof(T), inherit: true).Any();

        var type = method.DeclaringType!;
        return Has<RequirePermissionAttribute>(method) || Has<RequirePermissionAttribute>(type)
            || Has<RequireSuperUserAttribute>(method) || Has<RequireSuperUserAttribute>(type)
            || Has<RequirePlatformAdminAttribute>(method) || Has<RequirePlatformAdminAttribute>(type)
            || Has<AllowAnonymousAttribute>(method) || Has<AllowAnonymousAttribute>(type);
    }

    private static IEnumerable<MethodInfo> AllReadActions()
    {
        var controllers = ApiAssembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);

        foreach (var c in controllers)
        {
            foreach (var m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (IsRead(m)) yield return m;
            }
        }
    }

    [Fact]
    public void Every_read_controller_action_has_an_authorization_decision()
    {
        var offenders = AllReadActions()
            .Where(m => !HasAuthorizationDecision(m))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .Where(name => !SelfServiceReadAllowlist.Contains(name))
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        Assert.True(
            offenders.Count == 0,
            $"These {offenders.Count} read actions expose tenant data behind only [Authorize], so any "
            + "authenticated tenant user can read them regardless of permissions:\n  "
            + string.Join("\n  ", offenders));
    }
}
