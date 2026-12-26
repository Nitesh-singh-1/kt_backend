using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KTransport.API.Authorization;
using KTransport.API.Common;
using KTransport.API.DTOs;
using KTransport.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KTransport.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    [RequireFeature(FeatureConstants.REPORTING)]
    public class ReportController : ControllerBase
    {
        private readonly IReportService _reportService;

        public ReportController(IReportService reportService)
        {
            _reportService = reportService;
        }

        [HttpGet("booking-register")]
        [RequirePermission("reports.booking_register.view")]
        public async Task<ActionResult<BookingRegisterReportDto>> GetBookingRegister(
            [FromQuery] DateOnly? fromDate = null,
            [FromQuery] DateOnly? toDate = null)
        {
            var report = await _reportService.GetBookingRegisterAsync(fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("trip-profitability")]
        [RequirePermission("reports.trip_profitability.view")]
        public async Task<ActionResult<TripProfitabilityReportDto>> GetTripProfitability(
            [FromQuery] DateOnly? fromDate = null,
            [FromQuery] DateOnly? toDate = null)
        {
            var report = await _reportService.GetTripProfitabilityReportAsync(fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("tax-summary")]
        [RequirePermission("reports.tax_summary.view")]
        public async Task<ActionResult<TaxSummaryReportDto>> GetTaxSummary(
            [FromQuery] DateOnly? fromDate = null,
            [FromQuery] DateOnly? toDate = null)
        {
            var report = await _reportService.GetTaxSummaryReportAsync(fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("party-outstanding")]
        [RequirePermission("reports.party_outstanding.view")]
        public async Task<ActionResult<List<PartyOutstandingReportDto>>> GetPartyOutstanding()
        {
            var report = await _reportService.GetPartyOutstandingReportAsync();
            return Ok(report);
        }

        [HttpGet("vendor-payables")]
        [RequirePermission("reports.vendor_payables.view")]
        public async Task<ActionResult<List<VendorPayableReportDto>>> GetVendorPayables()
        {
            var report = await _reportService.GetVendorPayableReportAsync();
            return Ok(report);
        }
    }
}
