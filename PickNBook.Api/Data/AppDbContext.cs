using Microsoft.EntityFrameworkCore;
using PickNBook.Api.Models.Entities;

namespace PickNBook.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<FlightBooking> FlightBookings => Set<FlightBooking>();
    public DbSet<FlightClassInventory> FlightClassInventories => Set<FlightClassInventory>();
    public DbSet<BusBooking> BusBookings => Set<BusBooking>();
    public DbSet<FlightReservation> FlightReservations => Set<FlightReservation>();
    public DbSet<BusReservation> BusReservations => Set<BusReservation>();
    public DbSet<BusReservationPassenger> BusReservationPassengers => Set<BusReservationPassenger>();
    public DbSet<FlightReservationPassenger> FlightReservationPassengers => Set<FlightReservationPassenger>();
    public DbSet<Traveler> Travelers => Set<Traveler>();
    public DbSet<FlightRouteStat> FlightRouteStats => Set<FlightRouteStat>();
    public DbSet<BusRouteStat> BusRouteStats => Set<BusRouteStat>();
    public DbSet<FlightSeat> FlightSeats => Set<FlightSeat>();
    public DbSet<BusSeat> BusSeats => Set<BusSeat>();
    public DbSet<BusDiscount> BusDiscounts => Set<BusDiscount>();
    public DbSet<BusCoupon> BusCoupons => Set<BusCoupon>();
    public DbSet<BusCouponUsage> BusCouponUsages => Set<BusCouponUsage>();
    public DbSet<BusConvenienceFee> BusConvenienceFees => Set<BusConvenienceFee>();
    public DbSet<BusSearchLog> BusSearchLogs => Set<BusSearchLog>();
    public DbSet<FlightDiscount> FlightDiscounts => Set<FlightDiscount>();
    public DbSet<FlightRemark> FlightRemarks => Set<FlightRemark>();
    public DbSet<FlightCoupon> FlightCoupons => Set<FlightCoupon>();
    public DbSet<FlightCouponUsage> FlightCouponUsages => Set<FlightCouponUsage>();
    public DbSet<FlightConvenienceFee> FlightConvenienceFees => Set<FlightConvenienceFee>();
    public DbSet<FlightSearchLog> FlightSearchLogs => Set<FlightSearchLog>();
    public DbSet<PendingAirline> PendingAirlines => Set<PendingAirline>();
    public DbSet<Airline> Airlines => Set<Airline>();
    public DbSet<AirlineWebcheckLink> AirlineWebcheckLinks => Set<AirlineWebcheckLink>();
    public DbSet<PopularDestination> PopularDestinations => Set<PopularDestination>();
    public DbSet<FlightCancellationRequest> FlightCancellationRequests => Set<FlightCancellationRequest>();
    public DbSet<FlightAmendmentRequest> FlightAmendmentRequests => Set<FlightAmendmentRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FlightBooking>(entity =>
        {
            entity.ToTable("flight_bookings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FlightNumber).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Airline).HasMaxLength(120).IsRequired();
            entity.Property(x => x.FromCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ToCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.CabinClass).HasMaxLength(30).IsRequired();
            entity.Property(x => x.PriceInr).HasPrecision(10, 2);
            entity.HasIndex(x => new { x.FromCity, x.ToCity, x.DepartureTime });
        });

        modelBuilder.Entity<BusBooking>(entity =>
        {
            entity.ToTable("bus_bookings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BusNumber).HasMaxLength(20).IsRequired();
            entity.Property(x => x.OperatorName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.BusType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.FromCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ToCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.BoardingPoint).HasMaxLength(120).IsRequired();
            entity.Property(x => x.DroppingPoint).HasMaxLength(120).IsRequired();
            entity.Property(x => x.PriceInr).HasPrecision(10, 2);
            entity.HasIndex(x => new { x.FromCity, x.ToCity, x.DepartureTime });
        });

        modelBuilder.Entity<FlightClassInventory>(entity =>
        {
            entity.ToTable("flight_class_inventories");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TravelClass).HasMaxLength(30).IsRequired();
            entity.Property(x => x.PriceInr).HasPrecision(10, 2);
            entity.HasIndex(x => new { x.FlightBookingId, x.TravelClass }).IsUnique();
            entity.HasOne(x => x.FlightBooking)
                .WithMany()
                .HasForeignKey(x => x.FlightBookingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FlightReservation>(entity =>
        {
            entity.ToTable("flight_reservations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BookingReference).HasMaxLength(40).IsRequired();
            entity.Property(x => x.UserId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.PassengerName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.PassengerPhone).HasMaxLength(30).IsRequired();
            entity.Property(x => x.PassengerEmail).HasMaxLength(150);
            entity.Property(x => x.TravelClass).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CancellationReason).HasMaxLength(300);
            entity.Property(x => x.TotalPriceInr).HasPrecision(10, 2);
            entity.Property(x => x.CustomerFareInr).HasPrecision(10, 2);
            entity.Property(x => x.NetFareInr).HasPrecision(10, 2);
            entity.Property(x => x.DiscountAmountInr).HasPrecision(10, 2);
            entity.Property(x => x.ConvenienceFeeInr).HasPrecision(10, 2);
            entity.Property(x => x.CouponCode).HasMaxLength(40);
            entity.HasIndex(x => x.BookingReference).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => x.PassengerPhone);
            entity.HasOne(x => x.FlightBooking)
                .WithMany()
                .HasForeignKey(x => x.FlightBookingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BusReservation>(entity =>
        {
            entity.ToTable("bus_reservations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BookingReference).HasMaxLength(40).IsRequired();
            entity.Property(x => x.UserId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.PassengerName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.PassengerPhone).HasMaxLength(30).IsRequired();
            entity.Property(x => x.PassengerEmail).HasMaxLength(150);
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CancellationReason).HasMaxLength(300);
            entity.Property(x => x.TotalPriceInr).HasPrecision(10, 2);
            entity.Property(x => x.CustomerFareInr).HasPrecision(10, 2);
            entity.Property(x => x.NetFareInr).HasPrecision(10, 2);
            entity.Property(x => x.DiscountAmountInr).HasPrecision(10, 2);
            entity.Property(x => x.ConvenienceFeeInr).HasPrecision(10, 2);
            entity.Property(x => x.CouponCode).HasMaxLength(40);
            entity.Property(x => x.CancellationChargeInr).HasPrecision(10, 2);
            entity.Property(x => x.RefundAmountInr).HasPrecision(10, 2);
            entity.HasIndex(x => x.BookingReference).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => x.PassengerPhone);
            entity.HasOne(x => x.BusBooking)
                .WithMany()
                .HasForeignKey(x => x.BusBookingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BusReservationPassenger>(entity =>
        {
            entity.ToTable("bus_reservation_passengers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Gender).HasMaxLength(20).IsRequired();
            entity.Property(x => x.SeatNumber).HasMaxLength(10);
            entity.HasIndex(x => x.BusReservationId);
            entity.HasOne(x => x.BusReservation)
                .WithMany()
                .HasForeignKey(x => x.BusReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FlightReservationPassenger>(entity =>
        {
            entity.ToTable("flight_reservation_passengers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.PassengerType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Gender).HasMaxLength(20).IsRequired();
            entity.Property(x => x.SeatNumber).HasMaxLength(10);
            entity.HasIndex(x => x.FlightReservationId);
            entity.HasOne(x => x.FlightReservation)
                .WithMany()
                .HasForeignKey(x => x.FlightReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Traveler>(entity =>
        {
            entity.ToTable("travelers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.UserId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Type).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(20).IsRequired();
            entity.Property(x => x.FirstName).HasMaxLength(80).IsRequired();
            entity.Property(x => x.LastName).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Gender).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(150).IsRequired();
            entity.Property(x => x.PhoneNo).HasMaxLength(30).IsRequired();
            entity.Property(x => x.PassportNo).HasMaxLength(40);
            entity.Property(x => x.Country).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => x.PhoneNo);
            entity.HasIndex(x => x.Email);
            entity.HasIndex(x => x.Type);
        });

        modelBuilder.Entity<FlightRouteStat>(entity =>
        {
            entity.ToTable("flight_route_stats");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FromCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ToCity).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.FromCity, x.ToCity }).IsUnique();
        });

        modelBuilder.Entity<BusRouteStat>(entity =>
        {
            entity.ToTable("bus_route_stats");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FromCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ToCity).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.FromCity, x.ToCity }).IsUnique();
        });

        modelBuilder.Entity<FlightSeat>(entity =>
        {
            entity.ToTable("flight_seats");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TravelClass).HasMaxLength(30).IsRequired();
            entity.Property(x => x.SeatCode).HasMaxLength(10).IsRequired();
            entity.HasIndex(x => new { x.FlightBookingId, x.TravelClass, x.SeatCode }).IsUnique();
            entity.HasIndex(x => new { x.FlightBookingId, x.TravelClass, x.IsBooked });
        });

        modelBuilder.Entity<BusSeat>(entity =>
        {
            entity.ToTable("bus_seats");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SeatCode).HasMaxLength(10).IsRequired();
            entity.HasIndex(x => new { x.BusBookingId, x.SeatCode }).IsUnique();
            entity.HasIndex(x => new { x.BusBookingId, x.IsBooked });
        });

        modelBuilder.Entity<BusDiscount>(entity =>
        {
            entity.ToTable("bus_discounts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.DiscountType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Value).HasPrecision(10, 2);
            entity.Property(x => x.UpdatedBy).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Remark).HasMaxLength(300);
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<BusCoupon>(entity =>
        {
            entity.ToTable("bus_coupons");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Value).HasPrecision(10, 2);
            entity.Property(x => x.CouponType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CouponCode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Remark).HasMaxLength(300);
            entity.HasIndex(x => x.CouponCode).IsUnique();
        });

        modelBuilder.Entity<BusCouponUsage>(entity =>
        {
            entity.ToTable("bus_coupon_usages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CouponCode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.CouponType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.BookingStatus).HasMaxLength(20).IsRequired();
            entity.Property(x => x.TotalFareInr).HasPrecision(10, 2);
            entity.Property(x => x.CouponValue).HasPrecision(10, 2);
            entity.Property(x => x.CouponAmountInr).HasPrecision(10, 2);
            entity.HasOne(x => x.BusReservation)
                .WithMany()
                .HasForeignKey(x => x.BusReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BusConvenienceFee>(entity =>
        {
            entity.ToTable("bus_convenience_fee");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FeeInr).HasPrecision(10, 2);
            entity.Property(x => x.UpdatedBy).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<BusSearchLog>(entity =>
        {
            entity.ToTable("bus_search_logs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.UserId).HasMaxLength(80);
            entity.Property(x => x.FromCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ToCity).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => x.SearchedAtUtc);
            entity.HasIndex(x => new { x.FromCity, x.ToCity });
        });

        modelBuilder.Entity<FlightDiscount>(entity =>
        {
            entity.ToTable("flight_discounts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Value).HasPrecision(10, 2);
            entity.Property(x => x.DiscountType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.UpdatedBy).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Remark).HasMaxLength(300);
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<FlightRemark>(entity =>
        {
            entity.ToTable("flight_remarks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceType).HasMaxLength(60).IsRequired();
            entity.Property(x => x.UpdatedBy).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Remark).HasMaxLength(500).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<FlightCoupon>(entity =>
        {
            entity.ToTable("flight_coupons");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Value).HasPrecision(10, 2);
            entity.Property(x => x.CouponType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CouponCode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Remark).HasMaxLength(300);
            entity.HasIndex(x => x.CouponCode).IsUnique();
        });

        modelBuilder.Entity<FlightCouponUsage>(entity =>
        {
            entity.ToTable("flight_coupon_usages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CouponCode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.CouponType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.BookingStatus).HasMaxLength(20).IsRequired();
            entity.Property(x => x.TotalFareInr).HasPrecision(10, 2);
            entity.Property(x => x.CouponValue).HasPrecision(10, 2);
            entity.Property(x => x.CouponAmountInr).HasPrecision(10, 2);
            entity.HasOne(x => x.FlightReservation)
                .WithMany()
                .HasForeignKey(x => x.FlightReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FlightConvenienceFee>(entity =>
        {
            entity.ToTable("flight_convenience_fee");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AmountType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Value).HasPrecision(10, 2);
            entity.Property(x => x.UpdatedBy).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<FlightSearchLog>(entity =>
        {
            entity.ToTable("flight_search_logs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.UserId).HasMaxLength(80);
            entity.Property(x => x.FromCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ToCity).HasMaxLength(80).IsRequired();
            entity.Property(x => x.TripType).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => x.SearchedAtUtc);
            entity.HasIndex(x => new { x.FromCity, x.ToCity });
        });

        modelBuilder.Entity<PendingAirline>(entity =>
        {
            entity.ToTable("pending_airlines");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AirlineCode).HasMaxLength(10).IsRequired();
            entity.Property(x => x.FareType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.UpdatedBy).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Remark).HasMaxLength(300);
        });

        modelBuilder.Entity<Airline>(entity =>
        {
            entity.ToTable("airlines");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Code).HasMaxLength(10).IsRequired();
            entity.Property(x => x.ImageUrl).HasMaxLength(500);
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<AirlineWebcheckLink>(entity =>
        {
            entity.ToTable("airline_webcheck_links");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Airline).HasMaxLength(120).IsRequired();
            entity.Property(x => x.AirlineCode).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Url).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => x.AirlineCode);
        });

        modelBuilder.Entity<PopularDestination>(entity =>
        {
            entity.ToTable("popular_destinations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(120).IsRequired();
            entity.Property(x => x.SubTitle).HasMaxLength(180).IsRequired();
            entity.Property(x => x.ImageUrl).HasMaxLength(500);
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Placement).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Url).HasMaxLength(500);
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<FlightCancellationRequest>(entity =>
        {
            entity.ToTable("flight_cancellation_requests");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CancellationStatus).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CustomerRefundStatus).HasMaxLength(20).IsRequired();
            entity.Property(x => x.AdminRefundStatus).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CustomerRefundAmountInr).HasPrecision(10, 2);
            entity.Property(x => x.CustomerCancellationChargeInr).HasPrecision(10, 2);
            entity.Property(x => x.CustomerServiceChargeInr).HasPrecision(10, 2);
            entity.Property(x => x.AdminRefundAmountInr).HasPrecision(10, 2);
            entity.Property(x => x.AdminCancellationChargeInr).HasPrecision(10, 2);
            entity.Property(x => x.AdminServiceChargeInr).HasPrecision(10, 2);
            entity.Property(x => x.SupplierRemark).HasMaxLength(500);
            entity.Property(x => x.CustomerRemark).HasMaxLength(500);
            entity.Property(x => x.AdminRemark).HasMaxLength(500);
            entity.HasOne(x => x.FlightReservation)
                .WithMany()
                .HasForeignKey(x => x.FlightReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FlightAmendmentRequest>(entity =>
        {
            entity.ToTable("flight_amendment_requests");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AmendmentStatus).HasMaxLength(20).IsRequired();
            entity.Property(x => x.SupplierRemark).HasMaxLength(500);
            entity.Property(x => x.CustomerRemark).HasMaxLength(500);
            entity.Property(x => x.AdminRemark).HasMaxLength(500);
            entity.HasOne(x => x.FlightReservation)
                .WithMany()
                .HasForeignKey(x => x.FlightReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        base.OnModelCreating(modelBuilder);
    }
}
