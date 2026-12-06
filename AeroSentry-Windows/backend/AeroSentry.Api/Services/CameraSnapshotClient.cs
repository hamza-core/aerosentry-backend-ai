using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;

namespace AeroSentry.Api.Services;

// Fetches one still picture from a phone camera running the IP Webcam app (plain HTTP, with an optional login).
public class CameraSnapshotClient
{
    private readonly HttpClient _http;
    private readonly IConfiguration _config;

    public CameraSnapshotClient(HttpClient http, IConfiguration config)
    {
        _http = http;
        _config = config;
    }

    public async Task<byte[]> GetJpegAsync(Camera camera)
    {
        // IP Webcam serves one still picture at /shot.jpg (its live video is at /video).
        var path = _config.GetValue<string>("Media:MobileSnapshotPath", "/shot.jpg")!;
        Uri uri;
        try
        {
            uri = new UriBuilder("http", camera.Host, camera.Port, path).Uri;
        }
        catch (ArgumentException)   // safety check: for example a space inside the camera's address
        {
            throw new CameraSnapshotException("The camera address is not valid");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (camera.Username != null)
        {
            // IP Webcam protects itself with HTTP Basic login when a username and password are set.
            var login = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{camera.Username}:{camera.Password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", login);
        }

        try
        {
            using var response = await _http.SendAsync(request);

            var status = (int)response.StatusCode;
            if (status == 401 || status == 403)
            {
                throw new CameraSnapshotException("The camera refused the username or password");
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new CameraSnapshotException($"The camera answered {status}");
            }

            return await response.Content.ReadAsByteArrayAsync();
        }
        catch (HttpRequestException ex)
        {
            try
            {
                return await GetJpegViaCurlAsync(uri, camera);
            }
            catch
            {
                throw new CameraSnapshotException($"The camera is not reachable: {ex.Message}");
            }
        }
        catch (TaskCanceledException)
        {
            throw new CameraSnapshotException("The camera did not answer in time");
        }
    }

    // A second try with the "curl" program: on some networks .NET cannot reach a phone that curl can.
    private async Task<byte[]> GetJpegViaCurlAsync(Uri uri, Camera camera)
    {
        var psi = new ProcessStartInfo("curl")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("-sS");
        psi.ArgumentList.Add("--max-time");
        psi.ArgumentList.Add("6");
        if (camera.Username != null)
        {
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add($"{camera.Username}:{camera.Password}");
        }
        psi.ArgumentList.Add(uri.ToString());

        var started = Process.Start(psi);
        if (started == null)
        {
            throw new CameraSnapshotException("The camera is not reachable");
        }
        using var proc = started;
        using var ms = new MemoryStream();
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms);
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        await copyTask;
        var bytes = ms.ToArray();
        var err = await errTask;
        if (proc.ExitCode != 0 || bytes.Length == 0)
        {
            throw new CameraSnapshotException($"The camera is not reachable: {err}".Trim());
        }
        return bytes;
    }
}
