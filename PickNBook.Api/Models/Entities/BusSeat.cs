namespace PickNBook.Api.Models.Entities;

public class BusSeat
{
    public int Id { get; set; }
    public int BusBookingId { get; set; }
    public string SeatCode { get; set; } = string.Empty;
    public bool IsBooked { get; set; }
}
