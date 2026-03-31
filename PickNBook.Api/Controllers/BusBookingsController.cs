using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PickNBook.Api.Data;
using PickNBook.Api.Models.DTOs;
using PickNBook.Api.Models.Entities;
using PickNBook.Api.Services;

namespace PickNBook.Api.Controllers;

public class BusBookingsController(
    AppDbContext dbContext,
    IBookingNotificationService bookingNotificationService,
    ILogger<BusBookingsController> logger) : BaseApiController
{
    private const string UserIdHeaderName = "X-User-Id";
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);
    private static readonly string[] AllowedPassengerGenders = ["Male", "Female"];

    [HttpGet]
    public async Task<IActionResult> SearchBuses(
        [FromQuery] string? fromCity,
        [FromQuery] string? toCity,
        [FromQuery] DateOnly? date,
        [FromQuery(Name = "from")] string? from,
        [FromQuery(Name = "to")] string? to)
    {
        var requestedFrom = string.IsNullOrWhiteSpace(fromCity) ? from : fromCity;
        var requestedTo = string.IsNullOrWhiteSpace(toCity) ? to : toCity;

        if (date.HasValue)
        {
            await EnsureBusSchedulesForDateAsync(date.Value, requestedFrom?.Trim(), requestedTo?.Trim());
        }

        var queryable = dbContext.BusBookings.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(requestedFrom))
        {
            var fromValue = requestedFrom.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.FromCity, fromValue));
        }

        if (!string.IsNullOrWhiteSpace(requestedTo))
        {
            var toValue = requestedTo.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.ToCity, toValue));
        }

        if (date.HasValue)
        {
            var (startUtc, endUtc) = GetUtcRangeForIstDate(date.Value);
            queryable = queryable.Where(x => x.DepartureTime >= startUtc && x.DepartureTime < endUtc);
        }

        var buses = await queryable
            .OrderBy(x => x.DepartureTime)
            .Take(200)
            .ToListAsync();

        if (!string.IsNullOrWhiteSpace(requestedFrom) && !string.IsNullOrWhiteSpace(requestedTo))
        {
            await IncrementBusRouteSearchCounterAsync(
                requestedFrom.Trim(),
                requestedTo.Trim(),
                GetOptionalUserId(),
                date);
        }

        var response = buses.Select(x => new
        {
            x.Id,
            x.BusNumber,
            x.OperatorName,
            x.BusType,
            x.FromCity,
            x.ToCity,
            x.BoardingPoint,
            x.DroppingPoint,
            DepartureTimeUtc = x.DepartureTime,
            ArrivalTimeUtc = x.ArrivalTime,
            DepartureTimeIst = ToIst(x.DepartureTime),
            ArrivalTimeIst = ToIst(x.ArrivalTime),
            x.PriceInr,
            x.AvailableSeats,
            x.TotalSeats
        });

        return Ok(response);
    }

    [HttpGet("hot-routes")]
    public async Task<IActionResult> GetHotRoutes([FromQuery] string metric = "score")
    {
        var normalizedMetric = metric.Trim().ToLowerInvariant();
        if (normalizedMetric is not ("score" or "search" or "booking"))
        {
            return BadRequest("metric must be one of: score, search, booking.");
        }

        var stats = await dbContext.BusRouteStats
            .AsNoTracking()
            .ToListAsync();

        var ranked = normalizedMetric switch
        {
            "search" => stats.OrderByDescending(x => x.SearchCount).ThenByDescending(x => x.BookingCount),
            "booking" => stats.OrderByDescending(x => x.BookingCount).ThenByDescending(x => x.SearchCount),
            _ => stats.OrderByDescending(x => x.SearchCount + (x.BookingCount * 3)).ThenByDescending(x => x.BookingCount)
        };

        var response = ranked
            .Take(10)
            .Select(x => new
            {
                x.FromCity,
                x.ToCity,
                x.SearchCount,
                x.BookingCount,
                Score = x.SearchCount + (x.BookingCount * 3),
                x.LastSearchedAtUtc,
                x.LastBookedAtUtc
            });

        return Ok(response);
    }

    [HttpGet("{busId:int}/seats")]
    public async Task<IActionResult> GetBusSeatMap(int busId)
    {
        var bus = await dbContext.BusBookings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == busId);
        if (bus is null)
        {
            return NotFound("Bus not found.");
        }

        var seats = await dbContext.BusSeats
            .AsNoTracking()
            .Where(x => x.BusBookingId == busId)
            .OrderBy(x => x.SeatCode)
            .ToListAsync();

        var booked = seats.Count(x => x.IsBooked);
        var response = new SeatMapResponseDto
        {
            TripId = busId,
            TripType = "Bus",
            TotalSeats = seats.Count,
            BookedSeats = booked,
            AvailableSeats = seats.Count - booked,
            Seats = seats.Select(x => new SeatMapItemDto
            {
                SeatCode = x.SeatCode,
                IsBooked = x.IsBooked
            }).ToList()
        };

        return Ok(response);
    }

    [HttpPost("{busId:int}/book")]
    public async Task<IActionResult> BookBus(int busId, [FromBody] CreateBusBookingRequestDto request)
    {
        if (!TryGetCurrentUserId(out var userId, out var userIdError))
        {
            return BadRequest(userIdError);
        }

        var passengerValidationError = ValidateAndNormalizePassengers(request.Passengers, out var normalizedPassengers);
        if (passengerValidationError is not null)
        {
            return BadRequest(passengerValidationError);
        }

        if (string.IsNullOrWhiteSpace(request.PassengerPhone))
        {
            return BadRequest("PassengerPhone is required for contact.");
        }

        var contactName = string.IsNullOrWhiteSpace(request.PassengerName)
            ? normalizedPassengers![0].FullName
            : request.PassengerName.Trim();

        if (string.IsNullOrWhiteSpace(contactName))
        {
            return BadRequest("PassengerName is required for contact.");
        }

        var seatsRequired = normalizedPassengers!.Count;
        await using var transaction = await dbContext.Database.BeginTransactionAsync();

        var bus = await dbContext.BusBookings.FirstOrDefaultAsync(x => x.Id == busId);
        if (bus is null)
        {
            return NotFound("Bus not found.");
        }

        if (bus.DepartureTime <= DateTime.UtcNow)
        {
            return BadRequest("Cannot book a bus that already departed.");
        }

        if (bus.AvailableSeats < seatsRequired)
        {
            return BadRequest($"Only {bus.AvailableSeats} seats are available.");
        }

        var requestedSeatCodes = normalizedPassengers
            .Where(x => !string.IsNullOrWhiteSpace(x.SeatNumber))
            .Select(x => x.SeatNumber!)
            .ToList();

        if (requestedSeatCodes.Count != requestedSeatCodes.Distinct(StringComparer.OrdinalIgnoreCase).Count())
        {
            return BadRequest("Duplicate seat numbers in request.");
        }

        var autoSeatCount = normalizedPassengers.Count - requestedSeatCodes.Count;
        var seatAssignedPassengers = new List<string>();

        if (requestedSeatCodes.Count > 0)
        {
            foreach (var seatCode in requestedSeatCodes)
            {
                var updated = await dbContext.Database.ExecuteSqlRawAsync(
                    """
                    UPDATE bus_seats
                    SET "IsBooked" = TRUE
                    WHERE "BusBookingId" = {0}
                      AND "SeatCode" = {1}
                      AND "IsBooked" = FALSE;
                    """,
                    busId,
                    seatCode);

                if (updated == 0)
                {
                    await transaction.RollbackAsync();
                    return BadRequest($"Seat {seatCode} is already booked or does not exist.");
                }
            }

            seatAssignedPassengers.AddRange(requestedSeatCodes);
        }

        if (autoSeatCount > 0)
        {
            var autoSeats = await dbContext.BusSeats
                .FromSqlRaw(
                    """
                    UPDATE bus_seats
                    SET "IsBooked" = TRUE
                    WHERE "Id" IN (
                        SELECT "Id"
                        FROM bus_seats
                        WHERE "BusBookingId" = {0}
                          AND "IsBooked" = FALSE
                        ORDER BY "SeatCode"
                        FOR UPDATE SKIP LOCKED
                        LIMIT {1}
                    )
                    RETURNING "Id", "BusBookingId", "SeatCode", "IsBooked";
                    """,
                    busId,
                    autoSeatCount)
                .ToListAsync();

            if (autoSeats.Count < autoSeatCount)
            {
                await transaction.RollbackAsync();
                return BadRequest("Not enough seats available.");
            }

            seatAssignedPassengers.AddRange(autoSeats.Select(x => x.SeatCode));
        }

        bus.AvailableSeats -= seatsRequired;

        var baseFare = bus.PriceInr * seatsRequired;
        var convenienceFee = await GetActiveBusConvenienceFeeAsync();
        var couponCode = string.IsNullOrWhiteSpace(request.CouponCode) ? null : request.CouponCode.Trim();
        BusCoupon? appliedCoupon = null;
        decimal couponAmount = 0m;

        if (!string.IsNullOrWhiteSpace(couponCode))
        {
            var normalizedCoupon = couponCode.Trim().ToUpperInvariant();
            appliedCoupon = await dbContext.BusCoupons.FirstOrDefaultAsync(x =>
                x.CouponCode.ToUpper() == normalizedCoupon);

            if (appliedCoupon is null)
            {
                await transaction.RollbackAsync();
                return BadRequest("Invalid coupon code.");
            }

            if (!appliedCoupon.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            {
                await transaction.RollbackAsync();
                return BadRequest("Coupon is not active.");
            }

            var todayIst = DateOnly.FromDateTime(DateTime.UtcNow.Add(IndiaOffset));
            if (todayIst < appliedCoupon.StartDate || todayIst > appliedCoupon.ExpiryDate)
            {
                await transaction.RollbackAsync();
                return BadRequest("Coupon is not valid for today.");
            }

            if (appliedCoupon.UseLimit > 0 && appliedCoupon.UsedCount >= appliedCoupon.UseLimit)
            {
                await transaction.RollbackAsync();
                return BadRequest("Coupon usage limit reached.");
            }

            couponAmount = CalculateCouponAmount(baseFare, appliedCoupon);
            appliedCoupon.UsedCount += 1;
        }

        var customerFare = baseFare - couponAmount + convenienceFee;
        if (customerFare < 0)
        {
            customerFare = 0;
        }

        var reservation = new BusReservation
        {
            BookingReference = $"BS-{DateTime.UtcNow:yyyyMMddHHmmss}-{Random.Shared.Next(100, 1000)}",
            UserId = userId!,
            BusBookingId = bus.Id,
            PassengerName = contactName,
            PassengerPhone = request.PassengerPhone.Trim(),
            PassengerEmail = string.IsNullOrWhiteSpace(request.PassengerEmail) ? null : request.PassengerEmail.Trim(),
            SeatsBooked = seatsRequired,
            TotalPriceInr = customerFare,
            CustomerFareInr = customerFare,
            NetFareInr = baseFare,
            DiscountAmountInr = couponAmount,
            ConvenienceFeeInr = convenienceFee,
            CouponCode = string.IsNullOrWhiteSpace(couponCode) ? null : couponCode.Trim().ToUpperInvariant(),
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };

        dbContext.BusReservations.Add(reservation);
        await dbContext.SaveChangesAsync();

        var seatIndex = 0;
        var passengers = normalizedPassengers.Select(x =>
        {
            var seatCode = string.IsNullOrWhiteSpace(x.SeatNumber)
                ? seatAssignedPassengers[seatIndex++]
                : x.SeatNumber;

            return new BusReservationPassenger
            {
                BusReservationId = reservation.Id,
                FullName = x.FullName,
                Gender = x.Gender,
                SeatNumber = seatCode
            };
        }).ToList();

        dbContext.BusReservationPassengers.AddRange(passengers);

        if (appliedCoupon is not null && couponAmount > 0)
        {
            dbContext.BusCouponUsages.Add(new BusCouponUsage
            {
                BusReservationId = reservation.Id,
                CouponCode = appliedCoupon.CouponCode,
                UsedAtUtc = DateTime.UtcNow,
                TotalFareInr = customerFare,
                CouponType = appliedCoupon.CouponType,
                CouponValue = appliedCoupon.Value,
                CouponAmountInr = couponAmount,
                BookingStatus = reservation.Status
            });
        }

        await TrackBusRouteBookingCounterAsync(bus.FromCity, bus.ToCity);
        await dbContext.SaveChangesAsync();
        await transaction.CommitAsync();

        await TrySendBusBookingEmailAsync(reservation, bus, passengers);

        return CreatedAtAction(
            nameof(GetBusBookingById),
            new { bookingId = reservation.Id },
            MapBusReservation(reservation, bus, passengers));
    }

    [HttpGet("bookings")]
    public async Task<IActionResult> GetBusBookings([FromQuery] string? passengerPhone, [FromQuery] string? status)
    {
        if (!TryGetCurrentUserId(out var userId, out var userIdError))
        {
            return BadRequest(userIdError);
        }

        var queryable = dbContext.BusReservations
            .AsNoTracking()
            .Include(x => x.BusBooking)
            .Where(x => x.UserId == userId)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(passengerPhone))
        {
            var phone = passengerPhone.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.PassengerPhone, phone));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.Status, normalizedStatus));
        }

        var bookings = await queryable
            .OrderByDescending(x => x.BookedAtUtc)
            .Take(200)
            .ToListAsync();

        var bookingIds = bookings.Select(x => x.Id).ToList();
        var passengers = await dbContext.BusReservationPassengers
            .AsNoTracking()
            .Where(x => bookingIds.Contains(x.BusReservationId))
            .OrderBy(x => x.Id)
            .ToListAsync();

        var passengersByBooking = passengers
            .GroupBy(x => x.BusReservationId)
            .ToDictionary(x => x.Key, x => (IReadOnlyList<BusReservationPassenger>)x.ToList());

        var response = bookings
            .Where(x => x.BusBooking is not null)
            .Select(x =>
            {
                if (!passengersByBooking.TryGetValue(x.Id, out var passengerRows))
                {
                    passengerRows = Array.Empty<BusReservationPassenger>();
                }

                return MapBusReservation(x, x.BusBooking!, passengerRows);
            });

        return Ok(response);
    }

    [HttpGet("admin/bookings")]
    public async Task<IActionResult> GetAllBusBookings([FromQuery] string? passengerPhone, [FromQuery] string? status)
    {
        var queryable = dbContext.BusReservations
            .AsNoTracking()
            .Include(x => x.BusBooking)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(passengerPhone))
        {
            var phone = passengerPhone.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.PassengerPhone, phone));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            queryable = queryable.Where(x => EF.Functions.ILike(x.Status, normalizedStatus));
        }

        var bookings = await queryable
            .OrderByDescending(x => x.BookedAtUtc)
            .Take(500)
            .ToListAsync();

        var bookingIds = bookings.Select(x => x.Id).ToList();
        var passengers = await dbContext.BusReservationPassengers
            .AsNoTracking()
            .Where(x => bookingIds.Contains(x.BusReservationId))
            .OrderBy(x => x.Id)
            .ToListAsync();

        var passengersByBooking = passengers
            .GroupBy(x => x.BusReservationId)
            .ToDictionary(x => x.Key, x => (IReadOnlyList<BusReservationPassenger>)x.ToList());

        var response = bookings
            .Where(x => x.BusBooking is not null)
            .Select(x =>
            {
                if (!passengersByBooking.TryGetValue(x.Id, out var passengerRows))
                {
                    passengerRows = Array.Empty<BusReservationPassenger>();
                }

                return MapBusReservation(x, x.BusBooking!, passengerRows);
            });

        return Ok(response);
    }

    [HttpGet("bookings/{bookingId:int}")]
    public async Task<IActionResult> GetBusBookingById(int bookingId)
    {
        if (!TryGetCurrentUserId(out var userId, out var userIdError))
        {
            return BadRequest(userIdError);
        }

        var booking = await dbContext.BusReservations
            .AsNoTracking()
            .Include(x => x.BusBooking)
            .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId);

        if (booking is null || booking.BusBooking is null)
        {
            return NotFound("Booking not found.");
        }

        var passengers = await dbContext.BusReservationPassengers
            .AsNoTracking()
            .Where(x => x.BusReservationId == booking.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();

        return Ok(MapBusReservation(booking, booking.BusBooking, passengers));
    }

    [HttpPost("bookings/{bookingId:int}/cancel")]
    public async Task<IActionResult> CancelBusBooking(int bookingId, [FromQuery] string? reason)
    {
        if (!TryGetCurrentUserId(out var userId, out var userIdError))
        {
            return BadRequest(userIdError);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync();

        var booking = await dbContext.BusReservations
            .Include(x => x.BusBooking)
            .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId);

        if (booking is null || booking.BusBooking is null)
        {
            return NotFound("Booking not found.");
        }

        if (booking.Status == "Cancelled")
        {
            return BadRequest("Booking is already cancelled.");
        }

        booking.Status = "Cancelled";
        booking.CancelledAtUtc = DateTime.UtcNow;
        booking.CancellationReason = string.IsNullOrWhiteSpace(reason) ? "Cancelled by user" : reason.Trim();
        booking.BusBooking.AvailableSeats = Math.Min(booking.BusBooking.TotalSeats, booking.BusBooking.AvailableSeats + booking.SeatsBooked);
        booking.CancellationChargeInr = 0m;
        booking.RefundAmountInr = booking.TotalPriceInr;

        await dbContext.SaveChangesAsync();
        await transaction.CommitAsync();

        var passengers = await dbContext.BusReservationPassengers
            .AsNoTracking()
            .Where(x => x.BusReservationId == booking.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();

        return Ok(MapBusReservation(booking, booking.BusBooking, passengers));
    }

    private static object MapBusReservation(BusReservation reservation, BusBooking bus, IReadOnlyList<BusReservationPassenger> passengers)
    {
        var baseDto = new BookingResponseDto
        {
            BookingId = reservation.Id,
            BookingReference = reservation.BookingReference,
            TripType = "Bus",
            TripId = bus.Id,
            TripNumber = bus.BusNumber,
            ProviderName = bus.OperatorName,
            FromCity = bus.FromCity,
            ToCity = bus.ToCity,
            DepartureTimeUtc = bus.DepartureTime,
            ArrivalTimeUtc = bus.ArrivalTime,
            Status = reservation.Status,
            PassengerName = reservation.PassengerName,
            PassengerPhone = reservation.PassengerPhone,
            PassengerEmail = reservation.PassengerEmail,
            TravelClass = "Not Applicable",
            Adults = reservation.SeatsBooked,
            Children = 0,
            Infants = 0,
            SeatsBooked = reservation.SeatsBooked,
            TotalPriceInr = reservation.TotalPriceInr,
            BookedAtUtc = reservation.BookedAtUtc,
            CancelledAtUtc = reservation.CancelledAtUtc,
            CancellationReason = reservation.CancellationReason
        };

        var passengerDtos = passengers.Select(x => new BusPassengerResponseDto
        {
            Id = x.Id,
            FullName = x.FullName,
            Gender = x.Gender,
            SeatNumber = x.SeatNumber ?? string.Empty
        }).ToList();

        var maleCount = passengers.Count(x => x.Gender.Equals("Male", StringComparison.OrdinalIgnoreCase));
        var femaleCount = passengers.Count(x => x.Gender.Equals("Female", StringComparison.OrdinalIgnoreCase));

        return new
        {
            baseDto.BookingId,
            baseDto.BookingReference,
            baseDto.TripType,
            baseDto.TripId,
            baseDto.TripNumber,
            baseDto.ProviderName,
            baseDto.FromCity,
            baseDto.ToCity,
            baseDto.DepartureTimeUtc,
            baseDto.ArrivalTimeUtc,
            baseDto.Status,
            baseDto.PassengerName,
            baseDto.PassengerPhone,
            baseDto.PassengerEmail,
            baseDto.TravelClass,
            baseDto.Adults,
            baseDto.Children,
            baseDto.Infants,
            baseDto.SeatsBooked,
            baseDto.TotalPriceInr,
            reservation.CustomerFareInr,
            reservation.NetFareInr,
            reservation.DiscountAmountInr,
            reservation.ConvenienceFeeInr,
            reservation.CouponCode,
            baseDto.BookedAtUtc,
            baseDto.CancelledAtUtc,
            baseDto.CancellationReason,
            Passengers = passengerDtos,
            MaleCount = maleCount,
            FemaleCount = femaleCount
        };
    }

    private async Task IncrementBusRouteSearchCounterAsync(
        string fromCity,
        string toCity,
        string? userId,
        DateOnly? journeyDate)
    {
        var stat = await dbContext.BusRouteStats
            .FirstOrDefaultAsync(x => x.FromCity == fromCity && x.ToCity == toCity);

        if (stat is null)
        {
            dbContext.BusRouteStats.Add(new BusRouteStat
            {
                FromCity = fromCity,
                ToCity = toCity,
                SearchCount = 1,
                BookingCount = 0,
                LastSearchedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            stat.SearchCount += 1;
            stat.LastSearchedAtUtc = DateTime.UtcNow;
        }

        dbContext.BusSearchLogs.Add(new BusSearchLog
        {
            UserId = userId,
            FromCity = fromCity,
            ToCity = toCity,
            JourneyDate = journeyDate,
            SearchedAtUtc = DateTime.UtcNow
        });

        await dbContext.SaveChangesAsync();
    }

    private async Task TrackBusRouteBookingCounterAsync(string fromCity, string toCity)
    {
        var stat = await dbContext.BusRouteStats
            .FirstOrDefaultAsync(x => x.FromCity == fromCity && x.ToCity == toCity);

        if (stat is null)
        {
            dbContext.BusRouteStats.Add(new BusRouteStat
            {
                FromCity = fromCity,
                ToCity = toCity,
                SearchCount = 0,
                BookingCount = 1,
                LastBookedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            stat.BookingCount += 1;
            stat.LastBookedAtUtc = DateTime.UtcNow;
        }
    }

    private async Task<decimal> GetActiveBusConvenienceFeeAsync()
    {
        var feeRow = await dbContext.BusConvenienceFees
            .AsNoTracking()
            .OrderByDescending(x => x.UpdateDateUtc)
            .FirstOrDefaultAsync(x => x.Status == "Active");

        return feeRow?.FeeInr ?? 0m;
    }

    private static decimal CalculateCouponAmount(decimal baseFare, BusCoupon coupon)
    {
        var amount = coupon.CouponType.Equals("Percentage", StringComparison.OrdinalIgnoreCase)
            ? baseFare * (coupon.Value / 100m)
            : coupon.Value;

        if (amount < 0)
        {
            amount = 0;
        }

        if (amount > baseFare)
        {
            amount = baseFare;
        }

        return decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
    }

    private static string? ValidateAndNormalizePassengers(IReadOnlyList<CreateBusPassengerDto>? passengers, out List<CreateBusPassengerDto>? normalizedPassengers)
    {
        normalizedPassengers = null;

        if (passengers is null || passengers.Count == 0)
        {
            return "At least one passenger is required.";
        }

        normalizedPassengers = new List<CreateBusPassengerDto>();
        for (var i = 0; i < passengers.Count; i++)
        {
            var passenger = passengers[i];
            if (string.IsNullOrWhiteSpace(passenger.FullName))
            {
                return $"Passenger at index {i} has invalid FullName.";
            }

            var normalizedGender = AllowedPassengerGenders.FirstOrDefault(x =>
                x.Equals(passenger.Gender?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (normalizedGender is null)
            {
                return $"Passenger at index {i} has invalid Gender. Allowed values: {string.Join(", ", AllowedPassengerGenders)}.";
            }

            var normalizedSeat = NormalizeBusSeatCode(passenger.SeatNumber);
            if (!string.IsNullOrWhiteSpace(passenger.SeatNumber) && normalizedSeat is null)
            {
                return $"Passenger at index {i} has invalid SeatNumber. Use formats like U1 or L1.";
            }

            normalizedPassengers.Add(new CreateBusPassengerDto
            {
                FullName = passenger.FullName.Trim(),
                Gender = normalizedGender,
                SeatNumber = normalizedSeat
            });
        }

        return null;
    }

    private static string? NormalizeBusSeatCode(string? seatNumber)
    {
        if (string.IsNullOrWhiteSpace(seatNumber))
        {
            return null;
        }

        var value = seatNumber.Trim().ToUpperInvariant();
        if (value.StartsWith("U", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("L", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        if (int.TryParse(value, out var numeric) && numeric > 0)
        {
            return $"L{numeric}";
        }

        return null;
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

    private async Task EnsureBusSchedulesForDateAsync(DateOnly date, string? fromCity, string? toCity)
    {
        var templatesQuery = dbContext.BusBookings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(fromCity))
        {
            templatesQuery = templatesQuery.Where(x => EF.Functions.ILike(x.FromCity, fromCity));
        }

        if (!string.IsNullOrWhiteSpace(toCity))
        {
            templatesQuery = templatesQuery.Where(x => EF.Functions.ILike(x.ToCity, toCity));
        }

        var templateRows = await templatesQuery
            .OrderBy(x => x.Id)
            .Take(500)
            .ToListAsync();

        if (templateRows.Count == 0)
        {
            return;
        }

        var templates = templateRows
            .GroupBy(x =>
            {
                var depIst = ToIst(x.DepartureTime);
                return $"{x.BusNumber}|{x.FromCity}|{x.ToCity}|{depIst:HH:mm}";
            }, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToList();

        var (startUtc, endUtc) = GetUtcRangeForIstDate(date);
        var existingKeys = await dbContext.BusBookings
            .AsNoTracking()
            .Where(x => x.DepartureTime >= startUtc && x.DepartureTime < endUtc)
            .Select(x => new { x.BusNumber, x.FromCity, x.ToCity, x.DepartureTime })
            .ToListAsync();

        var existingSet = existingKeys
            .Select(x => $"{x.BusNumber}|{x.FromCity}|{x.ToCity}|{x.DepartureTime:O}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var toInsert = new List<BusBooking>();
        foreach (var template in templates)
        {
            var depIstTime = ToIst(template.DepartureTime).TimeOfDay;
            var depIst = new DateTime(date.Year, date.Month, date.Day, depIstTime.Hours, depIstTime.Minutes, 0, DateTimeKind.Unspecified);
            var depUtc = DateTime.SpecifyKind(depIst - IndiaOffset, DateTimeKind.Utc);
            var key = $"{template.BusNumber}|{template.FromCity}|{template.ToCity}|{depUtc:O}";
            if (existingSet.Contains(key))
            {
                continue;
            }

            var duration = template.ArrivalTime - template.DepartureTime;
            if (duration <= TimeSpan.Zero)
            {
                duration = TimeSpan.FromMinutes(300);
            }

            toInsert.Add(new BusBooking
            {
                BusNumber = template.BusNumber,
                OperatorName = template.OperatorName,
                BusType = template.BusType,
                FromCity = template.FromCity,
                ToCity = template.ToCity,
                BoardingPoint = template.BoardingPoint,
                DroppingPoint = template.DroppingPoint,
                DepartureTime = depUtc,
                ArrivalTime = depUtc.Add(duration),
                PriceInr = template.PriceInr,
                TotalSeats = template.TotalSeats,
                AvailableSeats = template.TotalSeats
            });
        }

        if (toInsert.Count > 0)
        {
            await dbContext.BusBookings.AddRangeAsync(toInsert);
            await dbContext.SaveChangesAsync();

            var seatsToInsert = new List<BusSeat>();
            foreach (var bus in toInsert)
            {
                var seatCodes = BuildBusSeatCodes(Math.Max(1, bus.TotalSeats));
                seatsToInsert.AddRange(seatCodes.Select(code => new BusSeat
                {
                    BusBookingId = bus.Id,
                    SeatCode = code,
                    IsBooked = false
                }));
            }

            if (seatsToInsert.Count > 0)
            {
                await dbContext.BusSeats.AddRangeAsync(seatsToInsert);
                await dbContext.SaveChangesAsync();
            }
        }
    }

    private static List<string> BuildBusSeatCodes(int totalSeats)
    {
        var upper = totalSeats / 2;
        var lower = totalSeats - upper;

        var seats = new List<string>(totalSeats);
        for (var i = 1; i <= lower; i++)
        {
            seats.Add($"L{i}");
        }

        for (var i = 1; i <= upper; i++)
        {
            seats.Add($"U{i}");
        }

        return seats;
    }

    private async Task TrySendBusBookingEmailAsync(
        BusReservation reservation,
        BusBooking bus,
        IReadOnlyList<BusReservationPassenger> passengers)
    {
        if (string.IsNullOrWhiteSpace(reservation.PassengerEmail))
        {
            return;
        }

        var seatNumbers = string.Join(", ",
            passengers
                .Select(x => x.SeatNumber)
                .Where(x => !string.IsNullOrWhiteSpace(x)));

        if (string.IsNullOrWhiteSpace(seatNumbers))
        {
            seatNumbers = "Auto-assigned";
        }

        var payload = new TicketEmailRequestDto
        {
            ToEmail = reservation.PassengerEmail,
            PassengerName = reservation.PassengerName,
            BookingReference = reservation.BookingReference,
            Airline = bus.OperatorName,
            Origin = bus.FromCity,
            Destination = bus.ToCity,
            DepartureTime = bus.DepartureTime,
            ArrivalTime = bus.ArrivalTime,
            Pnr = reservation.BookingReference,
            SeatNumber = seatNumbers,
            Terminal = bus.BoardingPoint,
            Price = reservation.TotalPriceInr,
            Currency = "INR",
            StopsCount = 0,
            DurationMinutes = (int)Math.Max(1, Math.Round((bus.ArrivalTime - bus.DepartureTime).TotalMinutes))
        };

        var sent = await bookingNotificationService.TrySendTicketEmailAsync(payload, HttpContext.RequestAborted);
        if (!sent)
        {
            logger.LogWarning("Bus booking email send failed for booking {BookingReference}", reservation.BookingReference);
        }
    }

    private bool TryGetCurrentUserId(out string? userId, out string? error)
    {
        userId = null;
        error = null;

        if (!Request.Headers.TryGetValue(UserIdHeaderName, out var values))
        {
            error = $"{UserIdHeaderName} header is required.";
            return false;
        }

        var value = values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(value))
        {
            error = $"{UserIdHeaderName} header cannot be empty.";
            return false;
        }

        userId = value.Trim();
        return true;
    }

    private string? GetOptionalUserId()
    {
        if (!Request.Headers.TryGetValue(UserIdHeaderName, out var values))
        {
            return null;
        }

        var value = values.FirstOrDefault();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
