namespace PickNBook.Api.Models.Entities;

public class FlightReservationPassenger
{
    public int Id { get; set; }
    public int FlightReservationId { get; set; }
    public FlightReservation? FlightReservation { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PassengerType { get; set; } = string.Empty;
    public string Gender { get; set; } = string.Empty;
    public string? SeatNumber { get; set; }
}
