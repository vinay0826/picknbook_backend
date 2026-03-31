using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PickNBook.Api.Data;
using PickNBook.Api.Models.DTOs;
using PickNBook.Api.Models.Entities;

namespace PickNBook.Api.Controllers;

[ApiController]
[Route("api/admin/bus")]
public class AdminBusController(AppDbContext dbContext) : ControllerBase
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);
    private static readonly string[] AllowedDiscountTypes = ["Percentage", "Fixed"];

    [HttpGet("bookings")]
    public async Task<IActionResult> GetBookingList(
        [FromQuery] string? status,
        [FromQuery] string? pnr,
        [FromQuery] DateOnly? journeyDate,
        [FromQuery] int limit = 200)
    {
        if (limit <= 0)
        {
            return BadRequest("limit must be greater than 0.");
        }

        limit = Math.Min(limit, 500);

        var queryable = dbContext.BusReservations
            .AsNoTracking()
            .Include(x => x.BusBooking)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.Status, normalized));
        }

        if (!string.IsNullOrWhiteSpace(pnr))
        {
            var normalized = pnr.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.BookingReference, normalized));
        }

        if (journeyDate.HasValue)
        {
            var (startUtc, endUtc) = GetUtcRangeForIstDate(journeyDate.Value);
            queryable = queryable.Where(x => x.BusBooking != null &&
                                             x.BusBooking.DepartureTime >= startUtc &&
                                             x.BusBooking.DepartureTime < endUtc);
        }

        var bookings = await queryable
            .OrderByDescending(x => x.BookedAtUtc)
            .Take(limit)
            .ToListAsync();

        var response = bookings
            .Where(x => x.BusBooking != null)
            .Select(x =>
            {
                var bus = x.BusBooking!;
                var departIst = ToIst(bus.DepartureTime);
                var arriveIst = ToIst(bus.ArrivalTime);
                var journeyDateIst = DateOnly.FromDateTime(departIst);
                var customerFare = x.CustomerFareInr > 0 ? x.CustomerFareInr : x.TotalPriceInr;
                var netFare = x.NetFareInr > 0 ? x.NetFareInr : x.TotalPriceInr;
                var profit = customerFare - netFare;

                return new
                {
                    x.Id,
                    BookingDateUtc = x.BookedAtUtc,
                    BookingDateIst = ToIst(x.BookedAtUtc),
                    Pax = x.SeatsBooked,
                    Segment = $"{bus.FromCity} - {bus.ToCity}",
                    JourneyDateIst = journeyDateIst,
                    DepartureTimeIst = departIst,
                    ArrivalTimeIst = arriveIst,
                    Pnr = x.BookingReference,
                    x.Status,
                    BusOperator = bus.OperatorName,
                    BusType = bus.BusType,
                    CustomerFareInr = customerFare,
                    NetFareInr = netFare,
                    ProfitInr = profit,
                    DiscountAmountInr = x.DiscountAmountInr,
                    ConvenienceFeeInr = x.ConvenienceFeeInr
                };
            })
            .ToList();

        return Ok(response);
    }

    [HttpGet("discounts")]
    public async Task<IActionResult> GetDiscounts()
    {
        var discounts = await dbContext.BusDiscounts
            .AsNoTracking()
            .OrderByDescending(x => x.EntryDateUtc)
            .ToListAsync();

        var response = discounts.Select(x => new
        {
            x.Id,
            x.Value,
            x.DiscountType,
            x.EntryDateUtc,
            x.UpdateDateUtc,
            x.UpdatedBy,
            x.Remark,
            x.Status
        });

        return Ok(response);
    }

    [HttpGet("discounts/{id:int}")]
    public async Task<IActionResult> GetDiscountById(int id)
    {
        var discount = await dbContext.BusDiscounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (discount is null)
        {
            return NotFound("Discount not found.");
        }

        return Ok(discount);
    }

    [HttpPost("discounts")]
    public async Task<IActionResult> CreateDiscount([FromBody] BusDiscountRequestDto request)
    {
        var error = ValidateDiscountRequest(request);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var now = DateTime.UtcNow;
        var row = new BusDiscount
        {
            Value = request.Value,
            DiscountType = NormalizeDiscountType(request.DiscountType),
            EntryDateUtc = now,
            UpdateDateUtc = now,
            UpdatedBy = NormalizeUpdatedBy(request.UpdatedBy),
            Remark = string.IsNullOrWhiteSpace(request.Remark) ? null : request.Remark.Trim(),
            Status = NormalizeStatus(request.Status)
        };

        dbContext.BusDiscounts.Add(row);
        await dbContext.SaveChangesAsync();

        return CreatedAtAction(nameof(GetDiscountById), new { id = row.Id }, row);
    }

    [HttpPut("discounts/{id:int}")]
    public async Task<IActionResult> UpdateDiscount(int id, [FromBody] BusDiscountRequestDto request)
    {
        var row = await dbContext.BusDiscounts.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null)
        {
            return NotFound("Discount not found.");
        }

        var error = ValidateDiscountRequest(request);
        if (error is not null)
        {
            return BadRequest(error);
        }

        row.Value = request.Value;
        row.DiscountType = NormalizeDiscountType(request.DiscountType);
        row.UpdateDateUtc = DateTime.UtcNow;
        row.UpdatedBy = NormalizeUpdatedBy(request.UpdatedBy);
        row.Remark = string.IsNullOrWhiteSpace(request.Remark) ? null : request.Remark.Trim();
        row.Status = NormalizeStatus(request.Status);

        await dbContext.SaveChangesAsync();
        return Ok(row);
    }

    [HttpDelete("discounts/{id:int}")]
    public async Task<IActionResult> DeleteDiscount(int id)
    {
        var row = await dbContext.BusDiscounts.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null)
        {
            return NotFound("Discount not found.");
        }

        dbContext.BusDiscounts.Remove(row);
        await dbContext.SaveChangesAsync();
        return Ok(new { message = "Discount deleted." });
    }

    [HttpGet("coupons")]
    public async Task<IActionResult> GetCoupons()
    {
        var coupons = await dbContext.BusCoupons
            .AsNoTracking()
            .OrderByDescending(x => x.EntryDateUtc)
            .ToListAsync();

        var response = coupons.Select(x => new
        {
            x.Id,
            x.Value,
            x.CouponType,
            x.CouponCode,
            x.StartDate,
            x.ExpiryDate,
            x.UseLimit,
            x.UsedCount,
            x.Status,
            x.EntryDateUtc,
            x.Remark
        });

        return Ok(response);
    }

    [HttpGet("coupons/{id:int}")]
    public async Task<IActionResult> GetCouponById(int id)
    {
        var coupon = await dbContext.BusCoupons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (coupon is null)
        {
            return NotFound("Coupon not found.");
        }

        return Ok(coupon);
    }

    [HttpPost("coupons")]
    public async Task<IActionResult> CreateCoupon([FromBody] BusCouponRequestDto request)
    {
        var error = ValidateCouponRequest(request);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var now = DateTime.UtcNow;
        var coupon = new BusCoupon
        {
            Value = request.Value,
            CouponType = NormalizeDiscountType(request.CouponType),
            CouponCode = request.CouponCode.Trim().ToUpperInvariant(),
            StartDate = request.StartDate,
            ExpiryDate = request.ExpiryDate,
            UseLimit = request.UseLimit,
            UsedCount = 0,
            Status = NormalizeStatus(request.Status),
            EntryDateUtc = now,
            Remark = string.IsNullOrWhiteSpace(request.Remark) ? null : request.Remark.Trim()
        };

        dbContext.BusCoupons.Add(coupon);
        await dbContext.SaveChangesAsync();

        return CreatedAtAction(nameof(GetCouponById), new { id = coupon.Id }, coupon);
    }

    [HttpPut("coupons/{id:int}")]
    public async Task<IActionResult> UpdateCoupon(int id, [FromBody] BusCouponRequestDto request)
    {
        var coupon = await dbContext.BusCoupons.FirstOrDefaultAsync(x => x.Id == id);
        if (coupon is null)
        {
            return NotFound("Coupon not found.");
        }

        var error = ValidateCouponRequest(request);
        if (error is not null)
        {
            return BadRequest(error);
        }

        coupon.Value = request.Value;
        coupon.CouponType = NormalizeDiscountType(request.CouponType);
        coupon.CouponCode = request.CouponCode.Trim().ToUpperInvariant();
        coupon.StartDate = request.StartDate;
        coupon.ExpiryDate = request.ExpiryDate;
        coupon.UseLimit = request.UseLimit;
        coupon.Status = NormalizeStatus(request.Status);
        coupon.Remark = string.IsNullOrWhiteSpace(request.Remark) ? null : request.Remark.Trim();

        await dbContext.SaveChangesAsync();
        return Ok(coupon);
    }

    [HttpDelete("coupons/{id:int}")]
    public async Task<IActionResult> DeleteCoupon(int id)
    {
        var coupon = await dbContext.BusCoupons.FirstOrDefaultAsync(x => x.Id == id);
        if (coupon is null)
        {
            return NotFound("Coupon not found.");
        }

        dbContext.BusCoupons.Remove(coupon);
        await dbContext.SaveChangesAsync();
        return Ok(new { message = "Coupon deleted." });
    }

    [HttpGet("coupons/used")]
    public async Task<IActionResult> GetUsedCoupons([FromQuery] string? couponCode, [FromQuery] int limit = 200)
    {
        if (limit <= 0)
        {
            return BadRequest("limit must be greater than 0.");
        }

        limit = Math.Min(limit, 500);
        var queryable = dbContext.BusCouponUsages.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(couponCode))
        {
            var normalized = couponCode.Trim().ToUpperInvariant();
            queryable = queryable.Where(x => x.CouponCode.ToUpper() == normalized);
        }

        var rows = await queryable
            .OrderByDescending(x => x.UsedAtUtc)
            .Take(limit)
            .ToListAsync();

        var response = rows.Select(x => new
        {
            x.Id,
            BookingId = x.BusReservationId,
            x.CouponCode,
            UsedDateUtc = x.UsedAtUtc,
            x.TotalFareInr,
            x.CouponType,
            x.CouponValue,
            x.CouponAmountInr,
            x.BookingStatus
        });

        return Ok(response);
    }

    [HttpGet("convenience-fee")]
    public async Task<IActionResult> GetConvenienceFee()
    {
        var row = await dbContext.BusConvenienceFees
            .AsNoTracking()
            .OrderByDescending(x => x.UpdateDateUtc)
            .FirstOrDefaultAsync();

        if (row is null)
        {
            return Ok(new { message = "No convenience fee configured." });
        }

        return Ok(row);
    }

    [HttpPut("convenience-fee")]
    public async Task<IActionResult> UpdateConvenienceFee([FromBody] BusConvenienceFeeRequestDto request)
    {
        if (request.FeeInr < 0)
        {
            return BadRequest("Fee must be greater than or equal to 0.");
        }

        var now = DateTime.UtcNow;
        var row = await dbContext.BusConvenienceFees.FirstOrDefaultAsync();
        if (row is null)
        {
            row = new BusConvenienceFee
            {
                FeeInr = request.FeeInr,
                EntryDateUtc = now,
                UpdateDateUtc = now,
                UpdatedBy = NormalizeUpdatedBy(request.UpdatedBy),
                Status = NormalizeStatus(request.Status)
            };
            dbContext.BusConvenienceFees.Add(row);
        }
        else
        {
            row.FeeInr = request.FeeInr;
            row.UpdateDateUtc = now;
            row.UpdatedBy = NormalizeUpdatedBy(request.UpdatedBy);
            row.Status = NormalizeStatus(request.Status);
        }

        await dbContext.SaveChangesAsync();
        return Ok(row);
    }

    [HttpGet("cancellations")]
    public async Task<IActionResult> GetCancellations([FromQuery] int limit = 200)
    {
        if (limit <= 0)
        {
            return BadRequest("limit must be greater than 0.");
        }

        limit = Math.Min(limit, 500);
        var rows = await dbContext.BusReservations
            .AsNoTracking()
            .Include(x => x.BusBooking)
            .Where(x => x.Status == "Cancelled")
            .OrderByDescending(x => x.CancelledAtUtc)
            .Take(limit)
            .ToListAsync();

        var response = rows
            .Where(x => x.BusBooking != null)
            .Select(x =>
            {
                var bus = x.BusBooking!;
                var departIst = ToIst(bus.DepartureTime);
                var journeyDateIst = DateOnly.FromDateTime(departIst);
                var cancellationCharge = x.CancellationChargeInr ?? 0m;
                var refundAmount = x.RefundAmountInr ?? Math.Max(0m, x.TotalPriceInr - cancellationCharge);

                return new
                {
                    x.Id,
                    Pnr = x.BookingReference,
                    CancelledDateUtc = x.CancelledAtUtc,
                    Segment = $"{bus.FromCity} - {bus.ToCity}",
                    JourneyDateIst = journeyDateIst,
                    PassengerName = x.PassengerName,
                    AmountInr = x.TotalPriceInr,
                    CancellationChargeInr = cancellationCharge,
                    RefundAmountInr = refundAmount,
                    x.Status
                };
            })
            .ToList();

        return Ok(response);
    }

    [HttpGet("searches")]
    public async Task<IActionResult> GetSearchHistory([FromQuery] int limit = 200)
    {
        if (limit <= 0)
        {
            return BadRequest("limit must be greater than 0.");
        }

        limit = Math.Min(limit, 500);
        var rows = await dbContext.BusSearchLogs
            .AsNoTracking()
            .OrderByDescending(x => x.SearchedAtUtc)
            .Take(limit)
            .ToListAsync();

        var response = rows.Select(x => new
        {
            x.Id,
            x.UserId,
            x.FromCity,
            x.ToCity,
            x.JourneyDate,
            x.SearchedAtUtc
        });

        return Ok(response);
    }

    private static string? ValidateDiscountRequest(BusDiscountRequestDto request)
    {
        if (request.Value <= 0)
        {
            return "Value must be greater than 0.";
        }

        if (string.IsNullOrWhiteSpace(request.DiscountType))
        {
            return "DiscountType is required.";
        }

        if (!AllowedDiscountTypes.Contains(request.DiscountType.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return $"DiscountType must be one of: {string.Join(", ", AllowedDiscountTypes)}.";
        }

        return null;
    }

    private static string? ValidateCouponRequest(BusCouponRequestDto request)
    {
        if (request.Value <= 0)
        {
            return "Value must be greater than 0.";
        }

        if (string.IsNullOrWhiteSpace(request.CouponType))
        {
            return "CouponType is required.";
        }

        if (!AllowedDiscountTypes.Contains(request.CouponType.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return $"CouponType must be one of: {string.Join(", ", AllowedDiscountTypes)}.";
        }

        if (string.IsNullOrWhiteSpace(request.CouponCode))
        {
            return "CouponCode is required.";
        }

        if (request.ExpiryDate < request.StartDate)
        {
            return "ExpiryDate must be on or after StartDate.";
        }

        if (request.UseLimit < 0)
        {
            return "UseLimit must be greater than or equal to 0.";
        }

        return null;
    }

    private static string NormalizeDiscountType(string value)
    {
        var normalized = value.Trim();
        return AllowedDiscountTypes.First(x => x.Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeStatus(string? status)
    {
        return string.IsNullOrWhiteSpace(status) ? "Active" : status.Trim();
    }

    private static string NormalizeUpdatedBy(string? updatedBy)
    {
        return string.IsNullOrWhiteSpace(updatedBy) ? "system" : updatedBy.Trim();
    }

    private static (DateTime StartUtc, DateTime EndUtc) GetUtcRangeForIstDate(DateOnly date)
    {
        var startIst = new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, IndiaOffset);
        var endIst = startIst.AddDays(1);
        return (startIst.UtcDateTime, endIst.UtcDateTime);
    }

    private static DateTime ToIst(DateTime utcDateTime)
    {
        return DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc).Add(IndiaOffset);
    }
}
