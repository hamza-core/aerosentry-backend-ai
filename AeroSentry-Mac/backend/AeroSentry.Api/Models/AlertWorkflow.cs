namespace AeroSentry.Api.Models;

public class AlertActionType
{
    public string Code { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public bool AdminOnly { get; set; }
}

public class AlertTransition
{
    public string Action { get; set; } = string.Empty;
    public string FromStatus { get; set; } = string.Empty;
}

public class FlightAlert
{
    public Guid FlightLogId { get; set; }
    public Guid AlertId { get; set; }
}
