using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;

namespace AeroSentry.Api.Services;

// The only class that talks to the face service (port 8020). It finds faces in a picture and returns each face as a
// list of numbers (an "embedding"); two pictures of the same person give similar numbers.
public class FaceClient
{
    private readonly HttpClient _http;

    public FaceClient(HttpClient http)
    {
        _http = http;
    }

    // All faces in one picture. detSize: how hard to look for small faces (320 to 1920; bigger = finds smaller faces, slower).
    // cancel: lets the caller give up earlier than the normal time limit (used when an alarm is waiting).
    public async Task<FaceAnalysis> AnalyzeAsync(byte[] image, int? detSize = null, CancellationToken cancel = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(FileContent(image, "application/octet-stream"), "image", "picture");
        if (detSize != null)
        {
            form.Add(new StringContent(detSize.Value.ToString(CultureInfo.InvariantCulture)), "det_size");
        }

        // This one function never showed the service's own 503 text.
        var body = await SendAsync("api/faces/analyze", form, "The face service did not answer in time", false, cancel);
        return JsonSerializer.Deserialize<FaceAnalysis>(body)!;
    }

    // A short video of a person turning the head: the sharpest frame of each head position.
    public async Task<FaceVideoAnalysis> AnalyzeVideoAsync(byte[] video)
    {
        using var form = new MultipartFormDataContent();
        form.Add(FileContent(video, "application/octet-stream"), "video", "liveness.mp4");

        var body = await SendAsync("api/faces/analyze-video", form, "The face service did not finish the video in time", true);
        return JsonSerializer.Deserialize<FaceVideoAnalysis>(body)!;
    }

    // A video of one person facing the camera: up to 30 good frames.
    public async Task<FaceEnrollmentFrames> EnrollmentFramesAsync(byte[] video)
    {
        using var form = new MultipartFormDataContent();
        form.Add(FileContent(video, "application/octet-stream"), "video", "enrolment.video");

        var body = await SendAsync("api/faces/enrollment-frames", form, "The face service did not finish the video in time", true);
        return JsonSerializer.Deserialize<FaceEnrollmentFrames>(body)!;
    }

    // One live picture while enrolling: where is the face, is it good enough, how sharp?
    public async Task<FaceEnrollmentCheck> EnrollmentCheckAsync(byte[] image)
    {
        using var form = new MultipartFormDataContent();
        form.Add(FileContent(image, "application/octet-stream"), "image", "frame.jpg");

        var body = await SendAsync("api/faces/enrollment-check", form, "The face service did not answer in time", true);
        return JsonSerializer.Deserialize<FaceEnrollmentCheck>(body)!;
    }

    // The captured pictures: each is judged again and the 30 sharpest good ones are kept.
    public async Task<FaceEnrollmentFrames> EnrollmentImagesAsync(List<byte[]> images)
    {
        using var form = new MultipartFormDataContent();
        for (var i = 0; i < images.Count; i++)
        {
            form.Add(FileContent(images[i], "image/jpeg"), "images", $"frame{i + 1:00}.jpg");
        }

        var body = await SendAsync("api/faces/enrollment-images", form, "The face service did not finish the pictures in time", true);
        return JsonSerializer.Deserialize<FaceEnrollmentFrames>(body)!;
    }

    // ---- helpers ----

    private ByteArrayContent FileContent(byte[] bytes, string contentType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return content;
    }

    // Sends one request and returns the answer's text. Problems become our own exceptions:
    //   FaceRejectedException    = the picture is not usable
    //   FaceUnavailableException = the service is off, too slow or broken
    private async Task<string> SendAsync(string path, HttpContent form, string timeoutMessage, bool showServiceMessageOn503,
        CancellationToken cancel = default)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(path, form, cancel);
        }
        catch (HttpRequestException ex)
        {
            throw new FaceUnavailableException("The face service is not reachable", ex);
        }
        catch (TaskCanceledException ex)
        {
            throw new FaceUnavailableException(timeoutMessage, ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancel);

            if (response.IsSuccessStatusCode)
            {
                return body;
            }
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                throw new FaceRejectedException(ReadDetail(body));
            }
            if (showServiceMessageOn503 && response.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                throw new FaceUnavailableException(ReadDetail(body));
            }

            throw new FaceUnavailableException($"The face service answered {(int)response.StatusCode}");
        }
    }

    // The face service's errors look like {"detail": "..."}.
    private string ReadDetail(string body)
    {
        try
        {
            var detail = JsonDocument.Parse(body).RootElement.GetProperty("detail").GetString();
            if (detail == null)
            {
                return "The face service rejected the picture";
            }
            return detail;
        }
        catch (Exception)
        {
            return "The face service rejected the picture";
        }
    }
}
