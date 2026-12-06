using System.Text;
using AeroSentry.Api.Data;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Keeps the video server's settings file (mediamtx.yml) the same as the cameras in the database.
// MediaMTX reads the file again by itself, so a new camera works without editing anything by hand.
public class MediaMtxConfigService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly ILogger<MediaMtxConfigService> _logger;

    public MediaMtxConfigService(AppDbContext db, IConfiguration config, ILogger<MediaMtxConfigService> logger)
    {
        _db = db;
        _config = config;
        _logger = logger;
    }

    // One camera was added or changed.
    public async Task SyncCameraAsync(Camera camera)
    {
        await WriteFileAsync();
    }

    // One camera was deleted.
    public async Task RemoveCameraAsync(Guid cameraId)
    {
        await WriteFileAsync();
    }

    // At the start of the backend.
    public async Task SyncAllAsync()
    {
        await WriteFileAsync();
    }

    // Writes the whole file again from the cameras in the database. (Every change is already saved in the
    // database when this runs, so reading the database always gives the right list.)
    private async Task WriteFileAsync()
    {
        var path = _config.GetValue<string>("Media:MtxConfigPath", "")!;
        var enabled = _config.GetValue<bool>("Media:MtxManageConfig", false);
        if (!enabled || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // Only one request at a time may write the file.
        await Gate.WaitAsync();
        try
        {
            var cameras = await _db.Cameras.AsNoTracking().OrderBy(c => c.CreatedAtUtc).ToListAsync();

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Write a temporary file first, then swap it in, so MediaMTX never reads half a file.
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, BuildYaml(cameras), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);

            _logger.LogInformation("MediaMTX config synced: {Path} ({Count} camera paths)", path, cameras.Count);
        }
        finally
        {
            Gate.Release();
        }
    }

    private string BuildYaml(List<Camera> cameras)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Managed by AeroSentry backend (Media:MtxManageConfig=true).");
        sb.AppendLine("# This file is regenerated from camera records. Manual edits may be overwritten.");
        sb.AppendLine("# Camera path names are cam-<cameraId> to match backend playback/worker URLs.");
        sb.AppendLine();
        sb.AppendLine("logLevel: info");
        sb.AppendLine();
        AppendServerSettings(sb);
        sb.AppendLine("paths:");

        if (cameras.Count == 0)
        {
            sb.AppendLine("  {}");
            return sb.ToString();
        }

        foreach (var camera in cameras)
        {
            sb.AppendLine($"  cam-{camera.Id}:");
            sb.AppendLine($"    source: \"{EscapeYamlDoubleQuoted(BuildSourceUrl(camera))}\"");
            sb.AppendLine("    rtspTransport: tcp");
            sb.AppendLine("    sourceOnDemand: yes");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    // The video server's own settings, so it can be started with just: ./mediamtx ./mediamtx.yml
    // RTSP (only the camera worker uses it) listens on 127.0.0.1: this computer only.
    // HLS (8888) and WebRTC (8889) listen on every network address, so the apps on a phone can watch the video over
    // the Wi-Fi, at the same address as the backend. Nobody needs to log in to watch: use a network you trust.
    private void AppendServerSettings(StringBuilder sb)
    {
        // RTSP (the camera worker), over TCP only
        sb.AppendLine("rtspAddress: 127.0.0.1:8554");
        sb.AppendLine("rtspTransports: [tcp]");
        // HLS: the backup video of the apps. fmp4, because the low-latency kind kept restarting with a live phone stream
        sb.AppendLine("hlsAddress: :8888");
        sb.AppendLine("hlsVariant: fmp4");
        // WebRTC: the low-delay video of the apps
        sb.AppendLine("webrtc: yes");
        sb.AppendLine("webrtcAddress: :8889");
        sb.AppendLine("webrtcLocalUDPAddress: :8189");
        sb.AppendLine("webrtcLocalTCPAddress: :8189");
        sb.AppendLine("webrtcIPsFromInterfaces: yes");     // tell the phone this computer's Wi-Fi address by itself
        sb.AppendLine("webrtcAdditionalHosts: [127.0.0.1]");
        sb.AppendLine("webrtcAllowOrigins: ['http://localhost:5173']");
        // kinds of video this project does not use
        sb.AppendLine("rtmp: no");
        sb.AppendLine("srt: no");
        sb.AppendLine("moq: no");
        sb.AppendLine();
    }

    // Build the camera source URL MediaMTX should pull.
    // For IP Webcam, use an RTSP path like /h264.sdp. MediaMTX cannot pull MJPEG /video.
    private string BuildSourceUrl(Camera c)
    {
        // Rtsp and Onvif cameras use rtsp. A phone app uses http, except for its .sdp (H.264) addresses.
        var isPhonePictureStream = c.SourceType == "MobileApp" &&
            !c.StreamPath.EndsWith(".sdp", StringComparison.OrdinalIgnoreCase);
        var scheme = "rtsp";
        if (isPhonePictureStream)
        {
            scheme = "http";
        }

        var login = "";
        if (!string.IsNullOrWhiteSpace(c.Username))
        {
            login = Uri.EscapeDataString(c.Username);
            if (!string.IsNullOrEmpty(c.Password))
                login += ":" + Uri.EscapeDataString(c.Password);
            login += "@";
        }

        var path = c.StreamPath;
        if (path.Length > 0 && !path.StartsWith('/'))
            path = "/" + path;

        return $"{scheme}://{login}{c.Host}:{c.Port}{path}";
    }

    private string EscapeYamlDoubleQuoted(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
