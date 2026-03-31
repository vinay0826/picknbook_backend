using Microsoft.EntityFrameworkCore;
using PickNBook.Api.Models.Entities;

namespace PickNBook.Api.Data;

public static class DbSeeder
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    private static readonly string[] AllowedTravelClasses =
    [
        "Economy",
        "Premium Economy",
        "Business",
        "Premium Business",
        "First Class"
    ];

    private static readonly Dictionary<string, int> ClassSeatConfig = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Economy"] = 120,
        ["Premium Economy"] = 24,
        ["Business"] = 18,
        ["Premium Business"] = 12,
        ["First Class"] = 8
    };

    private static readonly Dictionary<string, decimal> ClassPriceMultiplier = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Economy"] = 1.00m,
        ["Premium Economy"] = 1.35m,
        ["Business"] = 2.00m,
        ["Premium Business"] = 2.40m,
        ["First Class"] = 3.20m
    };

    public static async Task SeedAsync(AppDbContext dbContext, CancellationToken cancellationToken = default)
    {
        await EnsureTablesAsync(dbContext, cancellationToken);

        var hasConvenienceFee = await dbContext.BusConvenienceFees.AnyAsync(cancellationToken);
        if (!hasConvenienceFee)
        {
            dbContext.BusConvenienceFees.Add(new BusConvenienceFee
            {
                FeeInr = 0m,
                EntryDateUtc = DateTime.UtcNow,
                UpdateDateUtc = DateTime.UtcNow,
                UpdatedBy = "system",
                Status = "Active"
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var hasFlightConvenienceFee = await dbContext.FlightConvenienceFees.AnyAsync(cancellationToken);
        if (!hasFlightConvenienceFee)
        {
            dbContext.FlightConvenienceFees.Add(new FlightConvenienceFee
            {
                AmountType = "Fixed",
                Value = 0m,
                EntryDateUtc = DateTime.UtcNow,
                UpdateDateUtc = DateTime.UtcNow,
                UpdatedBy = "system",
                Status = "Active"
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var hasBuses = await dbContext.BusBookings.AnyAsync(cancellationToken);
        if (!hasBuses)
        {
            var buses = BuildBusSeed();
            await dbContext.BusBookings.AddRangeAsync(buses, cancellationToken);
            Console.WriteLine($"Seeded {buses.Count} rows into bus_bookings.");
        }

        await EnsureNextWeekBusSchedulesAsync(dbContext, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        await EnsureRichNextWeekFlightDataAsync(dbContext, cancellationToken);
        await EnsureSeatMapsAsync(dbContext, cancellationToken);
    }

    private static async Task EnsureSeatMapsAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        await EnsureFlightSeatMapsAsync(dbContext, cancellationToken);
        await EnsureBusSeatMapsAsync(dbContext, cancellationToken);
    }

    private static async Task EnsureFlightSeatMapsAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var flights = await dbContext.FlightBookings
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (flights.Count == 0)
        {
            return;
        }

        var existing = await dbContext.FlightSeats
            .AsNoTracking()
            .Select(x => new { x.FlightBookingId, x.TravelClass, x.SeatCode })
            .ToListAsync(cancellationToken);

        var existingSet = existing
            .Select(x => $"{x.FlightBookingId}|{x.TravelClass}|{x.SeatCode}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var seatsToInsert = new List<FlightSeat>();
        foreach (var flight in flights)
        {
            foreach (var travelClass in AllowedTravelClasses)
            {
                if (!ClassSeatConfig.TryGetValue(travelClass, out var totalSeats) || totalSeats <= 0)
                {
                    continue;
                }

                var seatCodes = BuildFlightSeatCodes(totalSeats);
                foreach (var seatCode in seatCodes)
                {
                    var key = $"{flight.Id}|{travelClass}|{seatCode}";
                    if (existingSet.Contains(key))
                    {
                        continue;
                    }

                    seatsToInsert.Add(new FlightSeat
                    {
                        FlightBookingId = flight.Id,
                        TravelClass = travelClass,
                        SeatCode = seatCode,
                        IsBooked = false
                    });
                }
            }
        }

        if (seatsToInsert.Count > 0)
        {
            const int batchSize = 5000;
            for (var i = 0; i < seatsToInsert.Count; i += batchSize)
            {
                var batch = seatsToInsert.Skip(i).Take(batchSize).ToList();
                await dbContext.FlightSeats.AddRangeAsync(batch, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
            }
        }
    }

    private static async Task EnsureBusSeatMapsAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var buses = await dbContext.BusBookings
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (buses.Count == 0)
        {
            return;
        }

        var existing = await dbContext.BusSeats
            .AsNoTracking()
            .Select(x => new { x.BusBookingId, x.SeatCode })
            .ToListAsync(cancellationToken);

        var existingSet = existing
            .Select(x => $"{x.BusBookingId}|{x.SeatCode}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var seatsToInsert = new List<BusSeat>();
        foreach (var bus in buses)
        {
            var seatCodes = BuildBusSeatCodes(Math.Max(1, bus.TotalSeats));
            foreach (var seatCode in seatCodes)
            {
                var key = $"{bus.Id}|{seatCode}";
                if (existingSet.Contains(key))
                {
                    continue;
                }

                seatsToInsert.Add(new BusSeat
                {
                    BusBookingId = bus.Id,
                    SeatCode = seatCode,
                    IsBooked = false
                });
            }
        }

        if (seatsToInsert.Count > 0)
        {
            const int batchSize = 5000;
            for (var i = 0; i < seatsToInsert.Count; i += batchSize)
            {
                var batch = seatsToInsert.Skip(i).Take(batchSize).ToList();
                await dbContext.BusSeats.AddRangeAsync(batch, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
            }
        }
    }

    private static List<string> BuildFlightSeatCodes(int totalSeats)
    {
        var letters = new[] { 'A', 'B', 'C', 'D', 'E', 'F' };
        var seats = new List<string>(totalSeats);
        for (var i = 1; i <= totalSeats; i++)
        {
            var row = ((i - 1) / letters.Length) + 1;
            var letter = letters[(i - 1) % letters.Length];
            seats.Add($"{row}{letter}");
        }

        return seats;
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

    private static async Task EnsureTablesAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        const string createFlightTableSql = """
            CREATE TABLE IF NOT EXISTS flight_bookings (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightNumber" varchar(20) NOT NULL,
                "Airline" varchar(120) NOT NULL,
                "FromCity" varchar(80) NOT NULL,
                "ToCity" varchar(80) NOT NULL,
                "DepartureTime" timestamp with time zone NOT NULL,
                "ArrivalTime" timestamp with time zone NOT NULL,
                "PriceInr" numeric(10,2) NOT NULL,
                "AvailableSeats" integer NOT NULL,
                "TotalSeats" integer NOT NULL,
                "CabinClass" varchar(30) NOT NULL
            );
            """;

        const string createFlightClassInventoryTableSql = """
            CREATE TABLE IF NOT EXISTS flight_class_inventories (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightBookingId" integer NOT NULL REFERENCES flight_bookings("Id") ON DELETE CASCADE,
                "TravelClass" varchar(30) NOT NULL,
                "TotalSeats" integer NOT NULL,
                "AvailableSeats" integer NOT NULL,
                "PriceInr" numeric(10,2) NOT NULL
            );
            """;

        const string createBusTableSql = """
            CREATE TABLE IF NOT EXISTS bus_bookings (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "BusNumber" varchar(20) NOT NULL,
                "OperatorName" varchar(120) NOT NULL,
                "BusType" varchar(40) NOT NULL,
                "FromCity" varchar(80) NOT NULL,
                "ToCity" varchar(80) NOT NULL,
                "DepartureTime" timestamp with time zone NOT NULL,
                "ArrivalTime" timestamp with time zone NOT NULL,
                "PriceInr" numeric(10,2) NOT NULL,
                "AvailableSeats" integer NOT NULL,
                "TotalSeats" integer NOT NULL,
                "BoardingPoint" varchar(120) NOT NULL,
                "DroppingPoint" varchar(120) NOT NULL
            );
            """;

        const string createFlightReservationTableSql = """
            CREATE TABLE IF NOT EXISTS flight_reservations (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "BookingReference" varchar(40) NOT NULL,
                "UserId" varchar(80) NOT NULL DEFAULT 'demo-user',
                "FlightBookingId" integer NOT NULL REFERENCES flight_bookings("Id"),
                "PassengerName" varchar(120) NOT NULL,
                "PassengerPhone" varchar(30) NOT NULL,
                "PassengerEmail" varchar(150) NULL,
                "TravelClass" varchar(30) NOT NULL,
                "Adults" integer NOT NULL,
                "Children" integer NOT NULL,
                "Infants" integer NOT NULL,
                "SeatsBooked" integer NOT NULL,
                "TotalPriceInr" numeric(10,2) NOT NULL,
                "CustomerFareInr" numeric(10,2) NOT NULL DEFAULT 0,
                "NetFareInr" numeric(10,2) NOT NULL DEFAULT 0,
                "DiscountAmountInr" numeric(10,2) NOT NULL DEFAULT 0,
                "ConvenienceFeeInr" numeric(10,2) NOT NULL DEFAULT 0,
                "CouponCode" varchar(40) NULL,
                "Status" varchar(20) NOT NULL,
                "BookedAtUtc" timestamp with time zone NOT NULL,
                "CancelledAtUtc" timestamp with time zone NULL,
                "CancellationReason" varchar(300) NULL
            );
            """;

        const string createBusReservationTableSql = """
            CREATE TABLE IF NOT EXISTS bus_reservations (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "BookingReference" varchar(40) NOT NULL,
                "UserId" varchar(80) NOT NULL DEFAULT 'demo-user',
                "BusBookingId" integer NOT NULL REFERENCES bus_bookings("Id"),
                "PassengerName" varchar(120) NOT NULL,
                "PassengerPhone" varchar(30) NOT NULL,
                "PassengerEmail" varchar(150) NULL,
                "SeatsBooked" integer NOT NULL,
                "TotalPriceInr" numeric(10,2) NOT NULL,
                "CustomerFareInr" numeric(10,2) NOT NULL DEFAULT 0,
                "NetFareInr" numeric(10,2) NOT NULL DEFAULT 0,
                "DiscountAmountInr" numeric(10,2) NOT NULL DEFAULT 0,
                "ConvenienceFeeInr" numeric(10,2) NOT NULL DEFAULT 0,
                "CouponCode" varchar(40) NULL,
                "Status" varchar(20) NOT NULL,
                "BookedAtUtc" timestamp with time zone NOT NULL,
                "CancelledAtUtc" timestamp with time zone NULL,
                "CancellationReason" varchar(300) NULL,
                "CancellationChargeInr" numeric(10,2) NULL,
                "RefundAmountInr" numeric(10,2) NULL
            );
            """;

        const string createBusReservationPassengersTableSql = """
            CREATE TABLE IF NOT EXISTS bus_reservation_passengers (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "BusReservationId" integer NOT NULL REFERENCES bus_reservations("Id") ON DELETE CASCADE,
                "FullName" varchar(120) NOT NULL,
                "Gender" varchar(20) NOT NULL,
                "SeatNumber" varchar(10) NULL
            );
            """;

        const string createFlightReservationPassengersTableSql = """
            CREATE TABLE IF NOT EXISTS flight_reservation_passengers (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightReservationId" integer NOT NULL REFERENCES flight_reservations("Id") ON DELETE CASCADE,
                "FullName" varchar(120) NOT NULL,
                "PassengerType" varchar(20) NOT NULL,
                "Gender" varchar(20) NOT NULL,
                "SeatNumber" varchar(10) NULL
            );
            """;

        const string createTravelersTableSql = """
            CREATE TABLE IF NOT EXISTS travelers (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" varchar(80) NOT NULL DEFAULT 'demo-user',
                "Type" varchar(20) NOT NULL,
                "Title" varchar(20) NOT NULL,
                "FirstName" varchar(80) NOT NULL,
                "LastName" varchar(80) NOT NULL,
                "Gender" varchar(20) NOT NULL,
                "Dob" date NOT NULL,
                "Email" varchar(150) NOT NULL,
                "PhoneNo" varchar(30) NOT NULL,
                "PassportNo" varchar(40) NULL,
                "Country" varchar(80) NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "UpdatedAtUtc" timestamp with time zone NOT NULL
            );
            """;

        const string createFlightRouteStatsTableSql = """
            CREATE TABLE IF NOT EXISTS flight_route_stats (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FromCity" varchar(80) NOT NULL,
                "ToCity" varchar(80) NOT NULL,
                "SearchCount" bigint NOT NULL DEFAULT 0,
                "BookingCount" bigint NOT NULL DEFAULT 0,
                "LastSearchedAtUtc" timestamp with time zone NULL,
                "LastBookedAtUtc" timestamp with time zone NULL
            );
            """;

        const string createBusRouteStatsTableSql = """
            CREATE TABLE IF NOT EXISTS bus_route_stats (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FromCity" varchar(80) NOT NULL,
                "ToCity" varchar(80) NOT NULL,
                "SearchCount" bigint NOT NULL DEFAULT 0,
                "BookingCount" bigint NOT NULL DEFAULT 0,
                "LastSearchedAtUtc" timestamp with time zone NULL,
                "LastBookedAtUtc" timestamp with time zone NULL
            );
            """;

        const string createBusDiscountsTableSql = """
            CREATE TABLE IF NOT EXISTS bus_discounts (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "Value" numeric(10,2) NOT NULL,
                "DiscountType" varchar(20) NOT NULL,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "UpdateDateUtc" timestamp with time zone NOT NULL,
                "UpdatedBy" varchar(120) NOT NULL,
                "Remark" varchar(300) NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createBusCouponsTableSql = """
            CREATE TABLE IF NOT EXISTS bus_coupons (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "Value" numeric(10,2) NOT NULL,
                "CouponType" varchar(20) NOT NULL,
                "CouponCode" varchar(40) NOT NULL,
                "StartDate" date NOT NULL,
                "ExpiryDate" date NOT NULL,
                "UseLimit" integer NOT NULL DEFAULT 0,
                "UsedCount" integer NOT NULL DEFAULT 0,
                "Status" varchar(20) NOT NULL,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "Remark" varchar(300) NULL
            );
            """;

        const string createBusCouponUsageTableSql = """
            CREATE TABLE IF NOT EXISTS bus_coupon_usages (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "BusReservationId" integer NOT NULL REFERENCES bus_reservations("Id") ON DELETE CASCADE,
                "CouponCode" varchar(40) NOT NULL,
                "UsedAtUtc" timestamp with time zone NOT NULL,
                "TotalFareInr" numeric(10,2) NOT NULL,
                "CouponType" varchar(20) NOT NULL,
                "CouponValue" numeric(10,2) NOT NULL,
                "CouponAmountInr" numeric(10,2) NOT NULL,
                "BookingStatus" varchar(20) NOT NULL
            );
            """;

        const string createBusConvenienceFeeTableSql = """
            CREATE TABLE IF NOT EXISTS bus_convenience_fee (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FeeInr" numeric(10,2) NOT NULL,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "UpdateDateUtc" timestamp with time zone NOT NULL,
                "UpdatedBy" varchar(120) NOT NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createBusSearchLogTableSql = """
            CREATE TABLE IF NOT EXISTS bus_search_logs (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" varchar(80) NULL,
                "FromCity" varchar(80) NOT NULL,
                "ToCity" varchar(80) NOT NULL,
                "JourneyDate" date NULL,
                "SearchedAtUtc" timestamp with time zone NOT NULL
            );
            """;

        const string createFlightDiscountsTableSql = """
            CREATE TABLE IF NOT EXISTS flight_discounts (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "Value" numeric(10,2) NOT NULL,
                "DiscountType" varchar(20) NOT NULL,
                "Name" varchar(120) NOT NULL,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "UpdateDateUtc" timestamp with time zone NOT NULL,
                "UpdatedBy" varchar(120) NOT NULL,
                "Remark" varchar(300) NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createFlightRemarksTableSql = """
            CREATE TABLE IF NOT EXISTS flight_remarks (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "UpdateDateUtc" timestamp with time zone NOT NULL,
                "SourceType" varchar(60) NOT NULL,
                "UpdatedBy" varchar(120) NOT NULL,
                "Remark" varchar(500) NOT NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createFlightCouponsTableSql = """
            CREATE TABLE IF NOT EXISTS flight_coupons (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "Value" numeric(10,2) NOT NULL,
                "CouponType" varchar(20) NOT NULL,
                "CouponCode" varchar(40) NOT NULL,
                "StartDate" date NOT NULL,
                "ExpiryDate" date NOT NULL,
                "UseLimit" integer NOT NULL DEFAULT 0,
                "UsedCount" integer NOT NULL DEFAULT 0,
                "Status" varchar(20) NOT NULL,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "Remark" varchar(300) NULL
            );
            """;

        const string createFlightCouponUsageTableSql = """
            CREATE TABLE IF NOT EXISTS flight_coupon_usages (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightReservationId" integer NOT NULL REFERENCES flight_reservations("Id") ON DELETE CASCADE,
                "CouponCode" varchar(40) NOT NULL,
                "UsedAtUtc" timestamp with time zone NOT NULL,
                "TotalFareInr" numeric(10,2) NOT NULL,
                "CouponType" varchar(20) NOT NULL,
                "CouponValue" numeric(10,2) NOT NULL,
                "CouponAmountInr" numeric(10,2) NOT NULL,
                "BookingStatus" varchar(20) NOT NULL
            );
            """;

        const string createFlightConvenienceFeeTableSql = """
            CREATE TABLE IF NOT EXISTS flight_convenience_fee (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "AmountType" varchar(20) NOT NULL,
                "Value" numeric(10,2) NOT NULL,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "UpdateDateUtc" timestamp with time zone NOT NULL,
                "UpdatedBy" varchar(120) NOT NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createFlightSearchLogTableSql = """
            CREATE TABLE IF NOT EXISTS flight_search_logs (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" varchar(80) NULL,
                "FromCity" varchar(80) NOT NULL,
                "ToCity" varchar(80) NOT NULL,
                "DepartDate" date NULL,
                "ReturnDate" date NULL,
                "TripType" varchar(20) NOT NULL,
                "Adults" integer NOT NULL DEFAULT 1,
                "Children" integer NOT NULL DEFAULT 0,
                "Infants" integer NOT NULL DEFAULT 0,
                "SearchedAtUtc" timestamp with time zone NOT NULL
            );
            """;

        const string createPendingAirlinesTableSql = """
            CREATE TABLE IF NOT EXISTS pending_airlines (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "AirlineCode" varchar(10) NOT NULL,
                "FareType" varchar(40) NOT NULL,
                "UpdatedBy" varchar(120) NOT NULL,
                "UpdatedOnUtc" timestamp with time zone NOT NULL,
                "Remark" varchar(300) NULL
            );
            """;

        const string createAirlinesTableSql = """
            CREATE TABLE IF NOT EXISTS airlines (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "Name" varchar(120) NOT NULL,
                "Code" varchar(10) NOT NULL,
                "ImageUrl" varchar(500) NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createAirlineWebcheckLinksTableSql = """
            CREATE TABLE IF NOT EXISTS airline_webcheck_links (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "Airline" varchar(120) NOT NULL,
                "AirlineCode" varchar(10) NOT NULL,
                "Url" varchar(500) NOT NULL
            );
            """;

        const string createPopularDestinationsTableSql = """
            CREATE TABLE IF NOT EXISTS popular_destinations (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "EntryDateUtc" timestamp with time zone NOT NULL,
                "Title" varchar(120) NOT NULL,
                "SubTitle" varchar(180) NOT NULL,
                "ImageUrl" varchar(500) NULL,
                "Category" varchar(80) NOT NULL,
                "Placement" varchar(20) NOT NULL,
                "Url" varchar(500) NULL,
                "Status" varchar(20) NOT NULL
            );
            """;

        const string createFlightCancellationRequestsTableSql = """
            CREATE TABLE IF NOT EXISTS flight_cancellation_requests (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightReservationId" integer NOT NULL REFERENCES flight_reservations("Id") ON DELETE CASCADE,
                "RequestDateUtc" timestamp with time zone NOT NULL,
                "CancellationStatus" varchar(20) NOT NULL,
                "CustomerRefundStatus" varchar(20) NOT NULL,
                "AdminRefundStatus" varchar(20) NOT NULL,
                "CustomerRefundAmountInr" numeric(10,2) NOT NULL DEFAULT 0,
                "CustomerCancellationChargeInr" numeric(10,2) NOT NULL DEFAULT 0,
                "CustomerServiceChargeInr" numeric(10,2) NOT NULL DEFAULT 0,
                "AdminRefundAmountInr" numeric(10,2) NOT NULL DEFAULT 0,
                "AdminCancellationChargeInr" numeric(10,2) NOT NULL DEFAULT 0,
                "AdminServiceChargeInr" numeric(10,2) NOT NULL DEFAULT 0,
                "SupplierRemark" varchar(500) NULL,
                "CustomerRemark" varchar(500) NULL,
                "AdminRemark" varchar(500) NULL
            );
            """;

        const string createFlightAmendmentRequestsTableSql = """
            CREATE TABLE IF NOT EXISTS flight_amendment_requests (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightReservationId" integer NOT NULL REFERENCES flight_reservations("Id") ON DELETE CASCADE,
                "RequestDateUtc" timestamp with time zone NOT NULL,
                "AmendmentStatus" varchar(20) NOT NULL,
                "SupplierRemark" varchar(500) NULL,
                "CustomerRemark" varchar(500) NULL,
                "AdminRemark" varchar(500) NULL
            );
            """;

        const string dropBankUpiDetailsTableSql =
            """DROP TABLE IF EXISTS bank_upi_details CASCADE;""";

        const string dropBankDetailsTableSql =
            """DROP TABLE IF EXISTS bank_details CASCADE;""";

        const string createFlightSeatsTableSql = """
            CREATE TABLE IF NOT EXISTS flight_seats (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "FlightBookingId" integer NOT NULL REFERENCES flight_bookings("Id") ON DELETE CASCADE,
                "TravelClass" varchar(30) NOT NULL,
                "SeatCode" varchar(10) NOT NULL,
                "IsBooked" boolean NOT NULL DEFAULT FALSE
            );
            """;

        const string createBusSeatsTableSql = """
            CREATE TABLE IF NOT EXISTS bus_seats (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "BusBookingId" integer NOT NULL REFERENCES bus_bookings("Id") ON DELETE CASCADE,
                "SeatCode" varchar(10) NOT NULL,
                "IsBooked" boolean NOT NULL DEFAULT FALSE
            );
            """;

        const string createFlightIndexSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_bookings_route_time ON flight_bookings ("FromCity", "ToCity", "DepartureTime");""";

        const string createFlightClassInventoryUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_flight_class_inventories_flight_class ON flight_class_inventories ("FlightBookingId", "TravelClass");""";

        const string createBusIndexSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_bookings_route_time ON bus_bookings ("FromCity", "ToCity", "DepartureTime");""";

        const string createFlightReservationUniqueRefSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_flight_reservations_booking_reference ON flight_reservations ("BookingReference");""";

        const string createBusReservationUniqueRefSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_bus_reservations_booking_reference ON bus_reservations ("BookingReference");""";

        const string createFlightReservationPhoneSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_reservations_passenger_phone ON flight_reservations ("PassengerPhone");""";

        const string createFlightReservationUserIdSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_reservations_user_id ON flight_reservations ("UserId");""";

        const string createBusReservationPhoneSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_reservations_passenger_phone ON bus_reservations ("PassengerPhone");""";

        const string createBusReservationUserIdSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_reservations_user_id ON bus_reservations ("UserId");""";

        const string createBusReservationPassengersReservationSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_reservation_passengers_reservation_id ON bus_reservation_passengers ("BusReservationId");""";

        const string createFlightReservationPassengersReservationSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_reservation_passengers_reservation_id ON flight_reservation_passengers ("FlightReservationId");""";

        const string createTravelersPhoneSql =
            """CREATE INDEX IF NOT EXISTS ix_travelers_phone_no ON travelers ("PhoneNo");""";

        const string createTravelersEmailSql =
            """CREATE INDEX IF NOT EXISTS ix_travelers_email ON travelers ("Email");""";

        const string createTravelersTypeSql =
            """CREATE INDEX IF NOT EXISTS ix_travelers_type ON travelers ("Type");""";

        const string createTravelersUserIdSql =
            """CREATE INDEX IF NOT EXISTS ix_travelers_user_id ON travelers ("UserId");""";

        const string createFlightRouteStatsUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_flight_route_stats_route ON flight_route_stats ("FromCity", "ToCity");""";

        const string createBusRouteStatsUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_bus_route_stats_route ON bus_route_stats ("FromCity", "ToCity");""";

        const string createFlightSeatsUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_flight_seats_unique ON flight_seats ("FlightBookingId", "TravelClass", "SeatCode");""";

        const string createBusSeatsUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_bus_seats_unique ON bus_seats ("BusBookingId", "SeatCode");""";

        const string createFlightSeatsAvailableSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_seats_available ON flight_seats ("FlightBookingId", "TravelClass", "IsBooked");""";

        const string createBusSeatsAvailableSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_seats_available ON bus_seats ("BusBookingId", "IsBooked");""";

        const string createBusCouponsCodeUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_bus_coupons_code ON bus_coupons ("CouponCode");""";

        const string createBusCouponUsageBookingSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_coupon_usages_booking ON bus_coupon_usages ("BusReservationId");""";

        const string createBusCouponUsageCodeSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_coupon_usages_code ON bus_coupon_usages ("CouponCode");""";

        const string createBusSearchLogsRouteSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_search_logs_route ON bus_search_logs ("FromCity", "ToCity");""";

        const string createBusSearchLogsDateSql =
            """CREATE INDEX IF NOT EXISTS ix_bus_search_logs_date ON bus_search_logs ("SearchedAtUtc");""";

        const string createFlightCouponsCodeUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_flight_coupons_code ON flight_coupons ("CouponCode");""";

        const string createFlightCouponUsageBookingSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_coupon_usages_booking ON flight_coupon_usages ("FlightReservationId");""";

        const string createFlightCouponUsageCodeSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_coupon_usages_code ON flight_coupon_usages ("CouponCode");""";

        const string createFlightSearchLogsRouteSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_search_logs_route ON flight_search_logs ("FromCity", "ToCity");""";

        const string createFlightSearchLogsDateSql =
            """CREATE INDEX IF NOT EXISTS ix_flight_search_logs_date ON flight_search_logs ("SearchedAtUtc");""";

        const string createAirlinesCodeUniqueSql =
            """CREATE UNIQUE INDEX IF NOT EXISTS ix_airlines_code ON airlines ("Code");""";

        const string alterFlightReservationsTravelClassSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "TravelClass" varchar(30) NOT NULL DEFAULT 'Economy';""";

        const string alterFlightReservationsUserIdSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "UserId" varchar(80) NOT NULL DEFAULT 'demo-user';""";

        const string alterFlightReservationsAdultsSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "Adults" integer NOT NULL DEFAULT 1;""";

        const string alterFlightReservationsChildrenSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "Children" integer NOT NULL DEFAULT 0;""";

        const string alterFlightReservationsInfantsSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "Infants" integer NOT NULL DEFAULT 0;""";

        const string alterFlightReservationsCustomerFareSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "CustomerFareInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterFlightReservationsNetFareSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "NetFareInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterFlightReservationsDiscountAmountSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "DiscountAmountInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterFlightReservationsConvenienceFeeSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "ConvenienceFeeInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterFlightReservationsCouponCodeSql =
            """ALTER TABLE flight_reservations ADD COLUMN IF NOT EXISTS "CouponCode" varchar(40) NULL;""";

        const string updateFlightReservationFareSql = """
            UPDATE flight_reservations
            SET "CustomerFareInr" = CASE
                    WHEN "CustomerFareInr" IS NULL OR "CustomerFareInr" = 0 THEN "TotalPriceInr"
                    ELSE "CustomerFareInr"
                END,
                "NetFareInr" = CASE
                    WHEN "NetFareInr" IS NULL OR "NetFareInr" = 0 THEN "TotalPriceInr"
                    ELSE "NetFareInr"
                END
            WHERE "CustomerFareInr" IS NULL OR "CustomerFareInr" = 0
               OR "NetFareInr" IS NULL OR "NetFareInr" = 0;
            """;

        const string alterTravelersUserIdSql =
            """ALTER TABLE travelers ADD COLUMN IF NOT EXISTS "UserId" varchar(80) NOT NULL DEFAULT 'demo-user';""";

        const string alterBusReservationsUserIdSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "UserId" varchar(80) NOT NULL DEFAULT 'demo-user';""";

        const string alterBusReservationsCustomerFareSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "CustomerFareInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterBusReservationsNetFareSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "NetFareInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterBusReservationsDiscountAmountSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "DiscountAmountInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterBusReservationsConvenienceFeeSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "ConvenienceFeeInr" numeric(10,2) NOT NULL DEFAULT 0;""";

        const string alterBusReservationsCouponCodeSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "CouponCode" varchar(40) NULL;""";

        const string alterBusReservationsCancellationChargeSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "CancellationChargeInr" numeric(10,2) NULL;""";

        const string alterBusReservationsRefundAmountSql =
            """ALTER TABLE bus_reservations ADD COLUMN IF NOT EXISTS "RefundAmountInr" numeric(10,2) NULL;""";

        const string updateBusReservationFareSql = """
            UPDATE bus_reservations
            SET "CustomerFareInr" = CASE
                    WHEN "CustomerFareInr" IS NULL OR "CustomerFareInr" = 0 THEN "TotalPriceInr"
                    ELSE "CustomerFareInr"
                END,
                "NetFareInr" = CASE
                    WHEN "NetFareInr" IS NULL OR "NetFareInr" = 0 THEN "TotalPriceInr"
                    ELSE "NetFareInr"
                END
            WHERE "CustomerFareInr" IS NULL OR "CustomerFareInr" = 0
               OR "NetFareInr" IS NULL OR "NetFareInr" = 0;
            """;

        const string alterBusReservationPassengersSeatNumberSql =
            """ALTER TABLE bus_reservation_passengers ADD COLUMN IF NOT EXISTS "SeatNumber" varchar(10) NULL;""";

        await dbContext.Database.ExecuteSqlRawAsync(dropBankUpiDetailsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(dropBankDetailsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightClassInventoryTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightReservationTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusReservationTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusReservationPassengersTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightReservationPassengersTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createTravelersTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightRouteStatsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusRouteStatsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusDiscountsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusCouponsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusCouponUsageTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusConvenienceFeeTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusSearchLogTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightDiscountsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightRemarksTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightCouponsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightCouponUsageTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightConvenienceFeeTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightSearchLogTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createPendingAirlinesTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createAirlinesTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createAirlineWebcheckLinksTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createPopularDestinationsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightCancellationRequestsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightAmendmentRequestsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightSeatsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusSeatsTableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsTravelClassSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsUserIdSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsAdultsSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsChildrenSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsInfantsSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsCustomerFareSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsNetFareSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsDiscountAmountSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsConvenienceFeeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterFlightReservationsCouponCodeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(updateFlightReservationFareSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterTravelersUserIdSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsUserIdSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsCustomerFareSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsNetFareSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsDiscountAmountSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsConvenienceFeeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsCouponCodeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsCancellationChargeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationsRefundAmountSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(updateBusReservationFareSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(alterBusReservationPassengersSeatNumberSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightIndexSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightClassInventoryUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusIndexSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightReservationUniqueRefSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusReservationUniqueRefSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightReservationPhoneSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightReservationUserIdSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusReservationPhoneSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusReservationUserIdSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusReservationPassengersReservationSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightReservationPassengersReservationSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createTravelersPhoneSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createTravelersEmailSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createTravelersTypeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createTravelersUserIdSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightRouteStatsUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusRouteStatsUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightSeatsUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusSeatsUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightSeatsAvailableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusSeatsAvailableSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusCouponsCodeUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusCouponUsageBookingSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusCouponUsageCodeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusSearchLogsRouteSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createBusSearchLogsDateSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightCouponsCodeUniqueSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightCouponUsageBookingSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightCouponUsageCodeSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightSearchLogsRouteSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createFlightSearchLogsDateSql, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(createAirlinesCodeUniqueSql, cancellationToken);
    }

    private static async Task EnsureRichNextWeekFlightDataAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var (startUtc, endUtc) = NextWeekUtcRange();

        var flightCountInNextWeek = await dbContext.FlightBookings
            .CountAsync(x => x.DepartureTime >= startUtc && x.DepartureTime < endUtc, cancellationToken);

        var inventoryCount = await dbContext.FlightClassInventories.CountAsync(cancellationToken);
        var looksRichAlready = flightCountInNextWeek >= 1500 && inventoryCount >= flightCountInNextWeek * AllowedTravelClasses.Length;

        if (looksRichAlready)
        {
            await EnsureClassInventoryForAllFlightsAsync(dbContext, cancellationToken);
            Console.WriteLine("Rich next-week flight data already available.");
            return;
        }

        await dbContext.FlightReservations.ExecuteDeleteAsync(cancellationToken);
        await dbContext.FlightClassInventories.ExecuteDeleteAsync(cancellationToken);
        await dbContext.FlightBookings.ExecuteDeleteAsync(cancellationToken);

        var flights = BuildRichNextWeekFlightSeed();
        await dbContext.FlightBookings.AddRangeAsync(flights, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        var inventories = BuildClassInventories(flights);
        await dbContext.FlightClassInventories.AddRangeAsync(inventories, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        Console.WriteLine($"Seeded {flights.Count} rows into flight_bookings.");
        Console.WriteLine($"Seeded {inventories.Count} rows into flight_class_inventories.");
    }

    private static async Task EnsureClassInventoryForAllFlightsAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var flights = await dbContext.FlightBookings.AsNoTracking().ToListAsync(cancellationToken);
        if (flights.Count == 0)
        {
            return;
        }

        var existing = await dbContext.FlightClassInventories
            .AsNoTracking()
            .Select(x => new { x.FlightBookingId, x.TravelClass })
            .ToListAsync(cancellationToken);

        var existingSet = existing
            .Select(x => $"{x.FlightBookingId}|{x.TravelClass}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var toInsert = new List<FlightClassInventory>();
        foreach (var flight in flights)
        {
            foreach (var travelClass in AllowedTravelClasses)
            {
                var key = $"{flight.Id}|{travelClass}";
                if (existingSet.Contains(key))
                {
                    continue;
                }

                var total = ClassSeatConfig[travelClass];
                toInsert.Add(new FlightClassInventory
                {
                    FlightBookingId = flight.Id,
                    TravelClass = travelClass,
                    TotalSeats = total,
                    AvailableSeats = total,
                    PriceInr = decimal.Round(flight.PriceInr * ClassPriceMultiplier[travelClass], 2, MidpointRounding.AwayFromZero)
                });
            }
        }

        if (toInsert.Count > 0)
        {
            await dbContext.FlightClassInventories.AddRangeAsync(toInsert, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            Console.WriteLine($"Added {toInsert.Count} missing class inventory rows.");
        }
    }

    private static async Task EnsureNextWeekBusSchedulesAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var todayIst = DateTimeOffset.UtcNow.ToOffset(IndiaOffset).Date;
        var buses = await dbContext.BusBookings.OrderBy(x => x.Id).ToListAsync(cancellationToken);
        if (buses.Count == 0)
        {
            return;
        }

        for (var i = 0; i < buses.Count; i++)
        {
            var item = buses[i];
            var duration = item.ArrivalTime - item.DepartureTime;
            if (duration <= TimeSpan.Zero)
            {
                duration = TimeSpan.FromMinutes(300);
            }

            var oldDepartureIst = DateTime.SpecifyKind(item.DepartureTime, DateTimeKind.Utc).Add(IndiaOffset);
            var targetDateIst = todayIst.AddDays(7 + (i % 7));
            var targetDepartureIst = targetDateIst.Add(oldDepartureIst.TimeOfDay);
            var targetDepartureUtc = DateTime.SpecifyKind(targetDepartureIst, DateTimeKind.Unspecified) - IndiaOffset;

            item.DepartureTime = DateTime.SpecifyKind(targetDepartureUtc, DateTimeKind.Utc);
            item.ArrivalTime = item.DepartureTime.Add(duration);
        }
    }

    private static List<FlightBooking> BuildRichNextWeekFlightSeed()
    {
        var cities = new[]
        {
            "Delhi", "Mumbai", "Bengaluru", "Chennai", "Hyderabad",
            "Kolkata", "Pune", "Ahmedabad", "Jaipur", "Kochi"
        };

        var airlines = new[]
        {
            new AirlineDef("Air India", "AI"),
            new AirlineDef("IndiGo", "6E"),
            new AirlineDef("Vistara", "UK"),
            new AirlineDef("Akasa Air", "QP"),
            new AirlineDef("SpiceJet", "SG"),
            new AirlineDef("Air India Express", "IX")
        };

        var departureSlots = new[] { (6, 20), (12, 10), (19, 35) };
        var flights = new List<FlightBooking>();

        for (var day = 7; day <= 13; day++)
        {
            foreach (var fromCity in cities)
            {
                foreach (var toCity in cities)
                {
                    if (fromCity.Equals(toCity, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var slot in departureSlots)
                    {
                        var key = $"{fromCity}-{toCity}-{day}-{slot.Item1}:{slot.Item2}";
                        var hash = StableHash(key);
                        var airline = airlines[hash % airlines.Length];
                        var durationMinutes = 65 + (hash % 170); // 65m .. 234m

                        var departure = DepartureAtUtcFromIst(day, slot.Item1, slot.Item2);
                        var economyPrice = decimal.Round(2400m + (durationMinutes * 18m) + (hash % 1800), 2, MidpointRounding.AwayFromZero);
                        var totalSeats = ClassSeatConfig.Values.Sum();

                        flights.Add(new FlightBooking
                        {
                            FlightNumber = $"{airline.Code}-{100 + (hash % 900)}",
                            Airline = airline.Name,
                            FromCity = fromCity,
                            ToCity = toCity,
                            DepartureTime = departure,
                            ArrivalTime = departure.AddMinutes(durationMinutes),
                            PriceInr = economyPrice,
                            AvailableSeats = totalSeats,
                            TotalSeats = totalSeats,
                            CabinClass = "MultiClass"
                        });
                    }
                }
            }
        }

        return flights;
    }

    private static List<FlightClassInventory> BuildClassInventories(IEnumerable<FlightBooking> flights)
    {
        var rows = new List<FlightClassInventory>();
        foreach (var flight in flights)
        {
            foreach (var travelClass in AllowedTravelClasses)
            {
                var seats = ClassSeatConfig[travelClass];
                rows.Add(new FlightClassInventory
                {
                    FlightBookingId = flight.Id,
                    TravelClass = travelClass,
                    TotalSeats = seats,
                    AvailableSeats = seats,
                    PriceInr = decimal.Round(flight.PriceInr * ClassPriceMultiplier[travelClass], 2, MidpointRounding.AwayFromZero)
                });
            }
        }

        return rows;
    }

    private static List<BusBooking> BuildBusSeed()
    {
        var templates = new[]
        {
            new BusTemplate("PNB-B1001", "VRL Travels", "AC Sleeper", "Mumbai", "Pune", 1, 6, 0, 210, 850m, 18, 36, "Borivali", "Swargate"),
            new BusTemplate("PNB-B1002", "RedBus Partner", "Non-AC Seater", "Delhi", "Jaipur", 1, 7, 30, 300, 650m, 22, 44, "ISBT Kashmere Gate", "Sindhi Camp"),
            new BusTemplate("PNB-B1003", "SRS Travels", "AC Sleeper", "Bengaluru", "Chennai", 1, 22, 0, 390, 1200m, 14, 32, "Madiwala", "Koyambedu"),
            new BusTemplate("PNB-B1004", "Orange Travels", "Volvo Multi-Axle", "Hyderabad", "Bengaluru", 1, 21, 15, 510, 1450m, 16, 40, "MGBS", "Majestic"),
            new BusTemplate("PNB-B1005", "Gujarat Travels", "AC Seater", "Ahmedabad", "Udaipur", 2, 8, 45, 330, 980m, 20, 40, "Paldi", "Udaipole"),
            new BusTemplate("PNB-B1006", "Parveen Travels", "AC Sleeper", "Chennai", "Coimbatore", 2, 22, 30, 470, 1350m, 19, 36, "Perungalathur", "Gandhipuram"),
            new BusTemplate("PNB-B1007", "GreenLine", "Volvo AC", "Kolkata", "Bhubaneswar", 2, 20, 0, 430, 1250m, 17, 40, "Esplanade", "Baramunda"),
            new BusTemplate("PNB-B1008", "Neeta Tours", "AC Sleeper", "Goa", "Mumbai", 2, 18, 45, 710, 1650m, 12, 34, "Mapusa", "Dadar"),
            new BusTemplate("PNB-B1009", "RSRTC", "Non-AC Seater", "Jaipur", "Delhi", 3, 9, 15, 310, 620m, 25, 52, "Sindhi Camp", "ISBT Kashmere Gate"),
            new BusTemplate("PNB-B1010", "IntrCity", "AC Sleeper", "Lucknow", "Delhi", 3, 21, 0, 560, 1550m, 13, 30, "Alambagh", "Anand Vihar"),
            new BusTemplate("PNB-B1011", "TSRTC", "AC Seater", "Hyderabad", "Vijayawada", 3, 6, 50, 330, 900m, 24, 45, "Ameerpet", "Benz Circle"),
            new BusTemplate("PNB-B1012", "KSRTC", "Airavat AC", "Bengaluru", "Mysuru", 3, 7, 10, 190, 550m, 27, 43, "Satellite Bus Stand", "Mysuru Suburban"),
            new BusTemplate("PNB-B1013", "HRTC", "Volvo AC", "Delhi", "Chandigarh", 4, 5, 30, 260, 780m, 20, 40, "Majnu Ka Tila", "Sector 43"),
            new BusTemplate("PNB-B1014", "AbhiBus Partner", "AC Sleeper", "Pune", "Nagpur", 4, 20, 40, 720, 1750m, 11, 30, "Wakad", "Ravi Nagar"),
            new BusTemplate("PNB-B1015", "Patel Travels", "Non-AC Sleeper", "Surat", "Ahmedabad", 4, 23, 15, 270, 740m, 18, 40, "Adajan", "Geeta Mandir"),
            new BusTemplate("PNB-B1016", "Sangitam", "AC Sleeper", "Bhopal", "Indore", 5, 6, 45, 240, 620m, 21, 36, "Nadra Bus Stand", "Sarvate"),
            new BusTemplate("PNB-B1017", "Orange Travels", "AC Sleeper", "Visakhapatnam", "Hyderabad", 5, 19, 20, 760, 1850m, 10, 28, "Maddilapalem", "Miyapur"),
            new BusTemplate("PNB-B1018", "VRL Travels", "Volvo AC", "Mumbai", "Goa", 5, 20, 10, 690, 1700m, 9, 34, "Sion", "Panaji")
        };

        return templates.Select(t =>
        {
            var departure = DepartureAtUtcFromIst(t.DayOffset, t.DepartureHour, t.DepartureMinute);
            return new BusBooking
            {
                BusNumber = t.BusNumber,
                OperatorName = t.OperatorName,
                BusType = t.BusType,
                FromCity = t.FromCity,
                ToCity = t.ToCity,
                DepartureTime = departure,
                ArrivalTime = departure.AddMinutes(t.DurationMinutes),
                PriceInr = t.PriceInr,
                AvailableSeats = t.AvailableSeats,
                TotalSeats = t.TotalSeats,
                BoardingPoint = t.BoardingPoint,
                DroppingPoint = t.DroppingPoint
            };
        }).ToList();
    }

    private static (DateTime StartUtc, DateTime EndUtc) NextWeekUtcRange()
    {
        var todayIst = DateTimeOffset.UtcNow.ToOffset(IndiaOffset).Date;
        var startIst = new DateTimeOffset(todayIst.Year, todayIst.Month, todayIst.Day, 0, 0, 0, IndiaOffset).AddDays(7);
        var endIst = startIst.AddDays(7);
        return (startIst.UtcDateTime, endIst.UtcDateTime);
    }

    private static DateTime DepartureAtUtcFromIst(int dayOffset, int hour, int minute)
    {
        var todayIst = DateTimeOffset.UtcNow.ToOffset(IndiaOffset).Date;
        var date = todayIst.AddDays(dayOffset);
        var departureIst = new DateTimeOffset(date.Year, date.Month, date.Day, hour, minute, 0, IndiaOffset);
        return departureIst.UtcDateTime;
    }

    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in value)
            {
                hash = (hash * 31) + c;
            }

            return Math.Abs(hash);
        }
    }

    private sealed record BusTemplate(
        string BusNumber,
        string OperatorName,
        string BusType,
        string FromCity,
        string ToCity,
        int DayOffset,
        int DepartureHour,
        int DepartureMinute,
        int DurationMinutes,
        decimal PriceInr,
        int AvailableSeats,
        int TotalSeats,
        string BoardingPoint,
        string DroppingPoint);

    private sealed record AirlineDef(string Name, string Code);
}
