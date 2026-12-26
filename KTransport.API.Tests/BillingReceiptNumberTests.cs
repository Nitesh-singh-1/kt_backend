using System;
using KTransport.API.Services.Billing;
using Xunit;

namespace KTransport.API.Tests
{
    public class BillingReceiptNumberTests
    {
        [Fact]
        public void Uses_the_financial_year_the_payment_was_captured_in()
        {
            Assert.Equal("FP/2026-27/000042", BillingReceiptNumber.Build(new DateTime(2026, 12, 26), 42));
        }

        [Theory]
        // April starts a new financial year.
        [InlineData(2026, 4, 1, "FP/2026-27/000001")]
        [InlineData(2027, 3, 31, "FP/2026-27/000001")]
        // January to March still belong to the year that began the previous April — the case
        // a naive calendar-year implementation gets wrong for a quarter of every year.
        [InlineData(2027, 1, 15, "FP/2026-27/000001")]
        [InlineData(2027, 4, 1, "FP/2027-28/000001")]
        public void Rolls_over_in_April_not_January(int y, int m, int d, string expected)
        {
            Assert.Equal(expected, BillingReceiptNumber.Build(new DateTime(y, m, d), 1));
        }

        [Fact]
        public void Pads_the_payment_id_but_never_truncates_it()
        {
            Assert.Equal("FP/2026-27/000007", BillingReceiptNumber.Build(new DateTime(2026, 5, 1), 7));
            // Past six digits the number simply gets longer; losing digits would let two
            // payments share a receipt reference.
            Assert.Equal("FP/2026-27/1234567", BillingReceiptNumber.Build(new DateTime(2026, 5, 1), 1234567));
        }

        [Fact]
        public void Is_stable_for_the_same_payment()
        {
            var at = new DateTime(2026, 9, 9, 13, 45, 0, DateTimeKind.Utc);
            Assert.Equal(BillingReceiptNumber.Build(at, 99), BillingReceiptNumber.Build(at, 99));
        }

        [Fact]
        public void Two_digit_year_suffix_wraps_at_the_century()
        {
            Assert.Equal("FP/2099-00/000001", BillingReceiptNumber.Build(new DateTime(2099, 6, 1), 1));
        }
    }
}
