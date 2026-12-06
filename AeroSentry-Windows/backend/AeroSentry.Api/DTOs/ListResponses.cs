namespace AeroSentry.Api.DTOs;

// The one page format of the API: ?page=1&pageSize=20 in, { items, page, pageSize, totalCount } out.
// One plain class for each kind of list.
public class AlertListResponse
{
    public List<AlertResponse> Items { get; set; } = new List<AlertResponse>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
}

public class DetectionEventListResponse
{
    public List<DetectionEventResponse> Items { get; set; } = new List<DetectionEventResponse>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
}
