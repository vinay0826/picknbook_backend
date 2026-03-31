namespace PickNBook.Api.Models.DTOs;

public class SeatMapResponseDto
{
    public int TripId { get; set; }
    public string TripType { get; set; } = string.Empty;
    public string? TravelClass { get; set; }
    public int TotalSeats { get; set; }
    public int BookedSeats { get; set; }
    public int AvailableSeats { get; set; }
    public List<SeatMapItemDto> Seats { get; set; } = [];
}

public class SeatMapItemDto
{
    public string SeatCode { get; set; } = string.Empty;
    public bool IsBooked { get; set; }
}
