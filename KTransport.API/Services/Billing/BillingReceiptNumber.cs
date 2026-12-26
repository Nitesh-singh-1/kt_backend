namespace KTransport.API.Services.Billing
{
    /// <summary>
    /// Builds the reference printed on a payment receipt.
    ///
    /// Derived from the payment rather than stored, which keeps it stable for the life of the
    /// row: there is no counter to drift, no second document can claim the same number, and
    /// re-rendering an old receipt always reproduces the original reference.
    ///
    /// A consequence worth stating: the sequence has gaps, because payment ids are shared
    /// across tenants and not every payment is captured. A gap therefore does not mean a
    /// missing receipt. If a gapless per-tenant series is ever required for audit, that is a
    /// stored counter and a different design — it cannot be bolted onto this one.
    /// </summary>
    public static class BillingReceiptNumber
    {
        public const string Prefix = "FP";

        /// <summary>
        /// "FP/2026-27/000042" — the Indian financial year the payment was captured in,
        /// then the payment's own id.
        /// </summary>
        /// <param name="capturedUtc">When the money was taken.</param>
        /// <param name="paymentId">The billing_payments row id.</param>
        public static string Build(DateTime capturedUtc, long paymentId)
        {
            // The Indian financial year runs April to March, so January to March still
            // belongs to the year that began the previous April.
            var fyStart = capturedUtc.Month >= 4 ? capturedUtc.Year : capturedUtc.Year - 1;
            return $"{Prefix}/{fyStart}-{(fyStart + 1) % 100:D2}/{paymentId:D6}";
        }
    }
}
