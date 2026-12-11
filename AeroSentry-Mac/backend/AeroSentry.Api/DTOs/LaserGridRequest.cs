using System.ComponentModel.DataAnnotations;

namespace AeroSentry.Api.DTOs;

// Used for both create (POST) and update (PUT).
public class LaserGridRequest
{
    [Required, StringLength(200)]
    public string Name { get; set; } = string.Empty;

    [Range(1, 50)]
    public int Rows { get; set; }

    [Range(1, 50)]
    public int Columns { get; set; }

    [Range(0.1, 100)]
    public double SquareSizeMeters { get; set; }

    // Optional. The DEVICE_ID of the ESP32 that reads this grid's lasers ("grid-1").
    // Not sent = keep the current one; "" = this grid has no real lasers.
    [StringLength(50)]
    public string? DeviceId { get; set; }

    // Optional. The corner the drone starts from: TopLeft (the default), TopRight, BottomLeft or BottomRight.
    // Not sent = keep the current one.
    public string? OriginCorner { get; set; }
}
