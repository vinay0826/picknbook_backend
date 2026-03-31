namespace PickNBook.Api.Models.Entities;

public class BusReservationPassenger
{
    public int Id { get; set; }
    public int BusReservationId { get; set; }
    public BusReservation? BusReservation { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Gender { get; set; } = string.Empty;
    public string? SeatNumber { get; set; }
}
