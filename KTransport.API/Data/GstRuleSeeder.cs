using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KTransport.API.Models.Gst;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace KTransport.API.Data
{
    /// <summary>
    /// Startup handling for the GST rule table.
    ///
    /// The tax engine is entirely table-driven: with <c>gst_rules</c> empty it cannot resolve a
    /// single supply and throws GstRuleUnresolvedException for every calculation. That is exactly
    /// the state a fresh deployment starts in, and nothing surfaced it — the engine simply looked
    /// broken the first time anyone priced a consignment.
    ///
    /// GST rates are a legal matter, so the two environments are treated differently on purpose:
    ///
    ///   Development — seed a starter set so the engine is usable immediately. Every row is
    ///   stamped LOCAL-TEST-SEED, which is also what the platform-admin rule screen displays.
    ///
    ///   Anywhere else — seed NOTHING and log a loud warning instead. Silently inserting
    ///   unverified rates into a system that issues real tax invoices would be worse than an
    ///   obvious failure: the operator must load a CBIC-verified set through
    ///   POST /api/gst/rules/bulk (see kt_backend/scripts/gst/seed-G.json for the shape).
    ///
    /// Idempotent: it only ever acts when the table is completely empty, so an operator's own
    /// rules are never touched or duplicated.
    /// </summary>
    public static class GstRuleSeeder
    {
        private const string SeedNote =
            "LOCAL-TEST-SEED (not an official citation) — VERIFY AGAINST CBIC BEFORE PRODUCTION";

        public static async Task EnsureRulesAsync(KTransportDbContext db, bool isDevelopment, ILogger logger)
        {
            if (await db.GstRules.AnyAsync()) return;

            if (!isDevelopment)
            {
                logger.LogWarning(
                    "GST rule table is EMPTY. The tax engine resolves every supply from this table, so "
                    + "GST calculation will fail until rules are loaded. Load a CBIC-verified set via "
                    + "POST /api/gst/rules/bulk (platform admin). No rules are auto-seeded outside "
                    + "Development because unverified rates must never reach real tax invoices.");
                return;
            }

            var rules = BuildDevStarterRules();
            db.GstRules.AddRange(rules);
            await db.SaveChangesAsync();

            logger.LogWarning(
                "Seeded {Count} PLACEHOLDER GST rules for Development. Every row is marked "
                + "'{Note}'. These are for local testing only — replace them before issuing real invoices.",
                rules.Count, SeedNote);
        }

        /// <summary>
        /// A starter set covering the shapes the booking flow actually hits: GTA forward charge
        /// (both schemes, intra and inter state), GTA reverse charge, non-GTA road transport, and
        /// the goods-based GTA exemptions that the GoodsCategory dimension exists for.
        /// </summary>
        private static List<GstRule> BuildDevStarterRules()
        {
            var from = new DateOnly(2024, 1, 1);
            var rules = new List<GstRule>();

            GstRule Base(
                GstServiceType service, bool isGta, bool consignmentNote, GtaTaxScheme scheme,
                RecipientCategory recipient, PosRelation pos, GstTaxTreatment treatment,
                string note, GoodsCategory? goods = null, bool itc = false)
                => new()
                {
                    Id = Guid.NewGuid(),
                    ServiceType = service,
                    ProviderIsGta = isGta,
                    IssuesConsignmentNote = consignmentNote,
                    ProviderGstRegistered = true,
                    GtaTaxScheme = scheme,
                    RecipientCategory = recipient,
                    PosRelation = pos,
                    GoodsCategory = goods,
                    TaxTreatment = treatment,
                    ItcEligibleForProvider = itc,
                    NotificationReference = $"{SeedNote} — {note}",
                    EffectiveFrom = from,
                    Active = true,
                    CreatedAt = DateTime.UtcNow,
                };

            // Splits a single GST rate into the CGST/SGST pair or the IGST leg, depending on
            // whether the place of supply is in the same state as the supplier.
            GstRule Rated(GstRule r, decimal rate)
            {
                r.GstRate = rate;
                if (r.PosRelation == PosRelation.InterState) r.IgstRate = rate;
                else { r.CgstRate = rate / 2m; r.SgstRate = rate / 2m; }
                return r;
            }

            foreach (var pos in new[] { PosRelation.IntraState, PosRelation.InterState })
            {
                foreach (var recipient in new[] { RecipientCategory.RegisteredBusiness, RecipientCategory.UnregisteredBusiness })
                {
                    // GTA, forward charge at the lower rate with no input credit to the transporter.
                    rules.Add(Rated(Base(GstServiceType.GtaRoadTransport, true, true, GtaTaxScheme.Fcm5NoItc,
                        recipient, pos, GstTaxTreatment.ForwardCharge, "GTA forward charge, lower rate, no ITC"), 0.05m));

                    // GTA, forward charge at the higher rate where the transporter keeps ITC.
                    rules.Add(Rated(Base(GstServiceType.GtaRoadTransport, true, true, GtaTaxScheme.Fcm12WithItc,
                        recipient, pos, GstTaxTreatment.ForwardCharge, "GTA forward charge, higher rate, with ITC", itc: true), 0.12m));

                    // Non-GTA road transport of goods — no consignment note issued.
                    rules.Add(Base(GstServiceType.NonGtaRoadTransport, false, false, GtaTaxScheme.NotApplicable,
                        recipient, pos, GstTaxTreatment.Exempt, "non-GTA road transport of goods"));

                    // Goods-based GTA exemptions: more specific than the rated rows above, so they
                    // win for the same tuple. This is the dimension the engine previously lacked.
                    foreach (var goods in new[]
                    {
                        GoodsCategory.AgriculturalProduce, GoodsCategory.MilkSaltFoodgrain,
                        GoodsCategory.OrganicManure, GoodsCategory.NewspaperOrMagazine,
                        GoodsCategory.ReliefMaterial, GoodsCategory.DefenceEquipment,
                    })
                    {
                        foreach (var scheme in new[] { GtaTaxScheme.Fcm5NoItc, GtaTaxScheme.Fcm12WithItc })
                        {
                            var r = Base(GstServiceType.GtaRoadTransport, true, true, scheme,
                                recipient, pos, GstTaxTreatment.Exempt,
                                $"GTA goods-based exemption ({goods})", goods: goods);
                            r.ExceptionsNote =
                                "Exempt because of WHAT is carried, not who pays. Confirm the exact goods "
                                + "wording and that the entry is still in force before relying on this row.";
                            rules.Add(r);
                        }
                    }
                }

                // GTA under reverse charge: the recipient pays, so no rate sits on the supply.
                var rcm = Base(GstServiceType.GtaRoadTransport, true, true, GtaTaxScheme.Rcm,
                    RecipientCategory.SpecifiedPersonRcm, pos, GstTaxTreatment.ReverseCharge,
                    "GTA reverse charge — tax payable by the recipient");
                rcm.RcmPayableBy = "Recipient";
                rules.Add(rcm);
            }

            return rules;
        }
    }
}
