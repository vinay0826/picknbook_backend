namespace PickNBook.Api.Models.DTOs;

public class BusDiscountRequestDto
{
    public decimal Value { get; set; }
    public string DiscountType { get; set; } = string.Empty;
    public string Status { get; set; } = "Active";
    public string UpdatedBy { get; set; } = string.Empty;
    public string? Remark { get; set; }
}

public class BusCouponRequestDto
{
    public decimal Value { get; set; }
    public string CouponType { get; set; } = string.Empty;
    public string CouponCode { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly ExpiryDate { get; set; }
    public int UseLimit { get; set; }
    public string Status { get; set; } = "Active";
    public string? Remark { get; set; }
}

public class BusConvenienceFeeRequestDto
{
    public decimal FeeInr { get; set; }
    public string Status { get; set; } = "Active";
    public string UpdatedBy { get; set; } = string.Empty;
}
