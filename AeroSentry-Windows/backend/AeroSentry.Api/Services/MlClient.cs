using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;

namespace AeroSentry.Api.Services;

// The only class that talks to the ML service (the frozen FastAPI service). Nothing else knows its URLs or its JSON.
public class MlClient
{
    private readonly HttpClient _http;

    public MlClient(HttpClient http)
    {
        _http = http;
    }

    // Never throws: when the ML service is down, Available is false.
    public async Task<MlHealthResponse> HealthAsync()
    {
        try
        {
            using var response = await _http.GetAsync("api/health");
            if (!response.IsSuccessStatusCode)
            {
                return new MlHealthResponse { Available = false, Message = $"ML service answered {(int)response.StatusCode}" };
            }

            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            var health = new MlHealthResponse();
            health.Available = true;
            health.YoloLoaded = json.GetProperty("yolo_loaded").GetBoolean();
            health.LstmLoaded = json.GetProperty("lstm_loaded").GetBoolean();
            health.Device = "";
            var device = json.GetProperty("device").GetString();
            if (device != null)
            {
                health.Device = device;
            }
            health.Message = "ML service is running";
            return health;
        }
        catch (HttpRequestException)
        {
            return new MlHealthResponse { Available = false, Message = "ML service is not reachable" };
        }
        catch (TaskCanceledException)   // too slow
        {
            return new MlHealthResponse { Available = false, Message = "ML service is not reachable" };
        }
    }

    public async Task<string> StartSessionAsync(
        double[][] top, double[][] bottom, int frameWidth, int frameHeight, double threshold)
    {
        // The ML service wants points as {"x":..,"y":..} objects (its README shows arrays, but the API does not).
        var topPoints = new List<Dictionary<string, double>>();
        foreach (var point in top)
        {
            var item = new Dictionary<string, double>();
            item["x"] = point[0];
            item["y"] = point[1];
            topPoints.Add(item);
        }
        var bottomPoints = new List<Dictionary<string, double>>();
        foreach (var point in bottom)
        {
            var item = new Dictionary<string, double>();
            item["x"] = point[0];
            item["y"] = point[1];
            bottomPoints.Add(item);
        }

        var data = new Dictionary<string, object>();
        data["wall_top_points"] = topPoints;
        data["wall_bottom_points"] = bottomPoints;
        data["frame_width"] = frameWidth;
        data["frame_height"] = frameHeight;
        var boundaries = JsonSerializer.Serialize(data);

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(boundaries), "boundaries");
        form.Add(new StringContent(threshold.ToString(CultureInfo.InvariantCulture)), "threshold");

        var json = await PostAsync("api/live/start", form);
        return json.RootElement.GetProperty("session_id").GetString()!;
    }

    public async Task<MlFrameResult> SendFrameAsync(string sessionId, byte[] jpeg, int frameIndex, double timestampSeconds)
    {
        var image = new ByteArrayContent(jpeg);
        image.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");

        using var form = new MultipartFormDataContent
        {
            { new StringContent(sessionId), "session_id" },
            { new StringContent(frameIndex.ToString(CultureInfo.InvariantCulture)), "frame_index" },
            { new StringContent(timestampSeconds.ToString(CultureInfo.InvariantCulture)), "timestamp_seconds" },
            { image, "frame", "frame.jpg" }
        };

        var json = await PostAsync("api/live/frame", form);
        return json.Deserialize<MlFrameResult>()!;
    }

    public async Task<MlSummary> StopSessionAsync(string sessionId)
    {
        using var form = new MultipartFormDataContent { { new StringContent(sessionId), "session_id" } };
        var json = await PostAsync("api/live/stop", form);
        return json.Deserialize<MlSummary>()!;
    }

    // One place that sends a request and turns ML failures into our own exceptions.
    private async Task<JsonDocument> PostAsync(string path, HttpContent content)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(path, content);
        }
        catch (HttpRequestException ex)
        {
            throw new MlUnavailableException("ML service is not reachable", ex);
        }
        catch (TaskCanceledException ex)
        {
            throw new MlUnavailableException("ML service timed out", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                return JsonDocument.Parse(body);
            }
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new MlSessionNotFoundException();
            }
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                throw new MlRejectedException(ReadDetail(body));
            }

            throw new MlUnavailableException($"ML service answered {(int)response.StatusCode}");
        }
    }

    // FastAPI errors look like {"detail": "..."}.
    private string ReadDetail(string body)
    {
        try
        {
            var detail = JsonDocument.Parse(body).RootElement.GetProperty("detail");
            if (detail.ValueKind == JsonValueKind.String)
            {
                return detail.GetString()!;
            }
            return detail.ToString();
        }
        catch (Exception)
        {
            return "ML service rejected the request";
        }
    }
}
