using System.Net.Sockets;
using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Admins manage cameras of properties they own. Guards can only read cameras of properties they are assigned to.
public class CameraService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly AccessService _access;
    private readonly CameraSnapshotClient _snapshotClient;
    private readonly MediaMtxConfigService _mediaMtx;
    private readonly ILogger<CameraService> _logger;

    public CameraService(AppDbContext db, IConfiguration config, AccessService access,
        CameraSnapshotClient snapshotClient, MediaMtxConfigService mediaMtx, ILogger<CameraService> logger)
    {
        _db = db;
        _config = config;
        _access = access;
        _snapshotClient = snapshotClient;
        _mediaMtx = mediaMtx;
        _logger = logger;
    }

    public async Task<List<CameraResponse>> ListAsync(Guid userId, string role, Guid propertyId)
    {
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }

        var cameras = await _db.Cameras
            .Where(c => c.PropertyId == propertyId)
            .OrderBy(c => c.Name)
            .ToListAsync();

        var responses = new List<CameraResponse>();
        foreach (var item in cameras)
        {
            responses.Add(CopyToResponse(item));
        }

        return responses;
    }

    public async Task<CameraResponse> GetAsync(Guid userId, string role, Guid propertyId, Guid cameraId)
    {
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            throw new ApiException(404, "Camera not found");
        }

        var camera = await _db.Cameras.FirstOrDefaultAsync(c => c.Id == cameraId && c.PropertyId == propertyId);
        if (camera == null)
        {
            throw new ApiException(404, "Camera not found");
        }

        return CopyToResponse(camera);
    }

    public async Task<CameraResponse> CreateAsync(Guid adminId, Guid propertyId, CameraRequest request)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property or camera not found");
        }

        var name = request.Name.Trim();
        if (await _db.Cameras.AnyAsync(c => c.PropertyId == propertyId && c.Name == name))
        {
            throw new ApiException(409, "A camera with this name already exists in this property");
        }

        var camera = new Camera { Id = Guid.NewGuid(), PropertyId = propertyId };
        CopyValues(camera, request);

        _db.Cameras.Add(camera);
        await _db.SaveChangesAsync();

        await UpdateVideoServerListAsync(camera);

        return CopyToResponse(camera);
    }

    public async Task<CameraResponse> UpdateAsync(Guid adminId, Guid propertyId, Guid cameraId, CameraRequest request)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property or camera not found");
        }

        var camera = await _db.Cameras.FirstOrDefaultAsync(c => c.Id == cameraId && c.PropertyId == propertyId);
        if (camera == null)
        {
            throw new ApiException(404, "Property or camera not found");
        }

        var name = request.Name.Trim();
        if (await _db.Cameras.AnyAsync(c => c.PropertyId == propertyId && c.Name == name && c.Id != cameraId))
        {
            throw new ApiException(409, "A camera with this name already exists in this property");
        }

        CopyValues(camera, request);
        await _db.SaveChangesAsync();

        await UpdateVideoServerListAsync(camera);

        return CopyToResponse(camera);
    }

    public async Task DeleteAsync(Guid adminId, Guid propertyId, Guid cameraId)
    {
        var camera = await FindOwnedCameraAsync(adminId, propertyId, cameraId);

        if (await _db.Walls.AnyAsync(w => w.CameraId == cameraId))
        {
            throw new ApiException(409, "This camera is used by a wall");
        }

        _db.Cameras.Remove(camera);
        await _db.SaveChangesAsync();

        try
        {
            await _mediaMtx.RemoveCameraAsync(cameraId);
        }
        catch (Exception ex)
        {
            // The camera is already deleted. The list is written again at the next start of the backend.
            _logger.LogWarning(ex, "Failed to sync MediaMTX config for camera change");
        }
    }

    // Only checks that host:port accepts a connection within 3 seconds.
    // It does not prove that video plays; that is seen when the stream is used.
    public async Task<CameraTestResponse> TestAsync(Guid adminId, Guid propertyId, CameraRequest request)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(request.Host.Trim(), request.Port, timeout.Token);
            return new CameraTestResponse { Reachable = true, Message = "Connected" };
        }
        catch (OperationCanceledException)
        {
            return new CameraTestResponse { Reachable = false, Message = "Timed out after 3 seconds" };
        }
        catch (SocketException ex)
        {
            return new CameraTestResponse { Reachable = false, Message = ex.SocketErrorCode.ToString() };
        }
    }

    public async Task<CameraSnapshot> GetSnapshotAsync(Guid adminId, Guid propertyId, Guid cameraId)
    {
        var camera = await FindOwnedCameraAsync(adminId, propertyId, cameraId);

        // The backend cannot read RTSP video. IP Webcam offers a plain HTTP picture, so it works.
        if (camera.SourceType != "MobileApp")
        {
            throw new ApiException(400,
                "A snapshot is only available for MobileApp (IP Webcam) cameras. For RTSP and ONVIF cameras, capture a frame from the playback stream.");
        }

        byte[] image;
        try
        {
            image = await _snapshotClient.GetJpegAsync(camera);
        }
        catch (CameraSnapshotException ex)
        {
            throw new ApiException(503, ex.Message);
        }

        int width;
        int height;
        if (!JpegInfo.TryReadSize(image, out width, out height))
        {
            throw new ApiException(503, "The camera did not return a JPEG picture");
        }

        return new CameraSnapshot { Image = image, Width = width, Height = height };
    }

    // ---- helpers ----

    private async Task<Camera> FindOwnedCameraAsync(Guid adminId, Guid propertyId, Guid cameraId)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }

        var camera = await _db.Cameras.FirstOrDefaultAsync(c => c.Id == cameraId && c.PropertyId == propertyId);
        if (camera == null)
        {
            throw new ApiException(404, "Camera not found");
        }

        return camera;
    }

    // Tells the video server about a new or changed camera. If that fails, the camera is still saved.
    private async Task UpdateVideoServerListAsync(Camera camera)
    {
        try
        {
            await _mediaMtx.SyncCameraAsync(camera);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to sync MediaMTX config for camera change");
        }
    }

    private void CopyValues(Camera camera, CameraRequest request)
    {
        var path = request.StreamPath.Trim();
        if (path.Length > 0 && !path.StartsWith('/'))
        {
            path = "/" + path;
        }

        camera.Name = request.Name.Trim();
        camera.SourceType = request.SourceType;
        camera.Host = request.Host.Trim();
        camera.Port = request.Port;
        camera.StreamPath = path;
        camera.Username = null;
        if (!string.IsNullOrWhiteSpace(request.Username))
        {
            camera.Username = request.Username.Trim();
        }
        camera.Password = null;
        if (!string.IsNullOrEmpty(request.Password))
        {
            camera.Password = request.Password;
        }
        camera.IsActive = request.IsActive;
    }

    // The apps play this address from the video server (MediaMTX). It contains no camera password.
    private string PlaybackUrl(Camera camera)
    {
        var videoServer = (_config.GetValue<string>("Media:HlsBase", "http://localhost:8888")!).TrimEnd('/');
        return $"{videoServer}/cam-{camera.Id}/index.m3u8";
    }

    private CameraResponse CopyToResponse(Camera camera)
    {
        CameraResponse response = new CameraResponse();
        response.Id = camera.Id;
        response.PropertyId = camera.PropertyId;
        response.Name = camera.Name;
        response.SourceType = camera.SourceType;
        response.Host = camera.Host;
        response.Port = camera.Port;
        response.StreamPath = camera.StreamPath;
        response.Username = camera.Username;
        response.HasPassword = camera.Password != null;
        response.PlaybackUrl = PlaybackUrl(camera);
        response.IsActive = camera.IsActive;
        response.CreatedAtUtc = camera.CreatedAtUtc;
        return response;
    }
}
