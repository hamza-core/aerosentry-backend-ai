using AeroSentry.Api.DTOs;

namespace AeroSentry.Api.Helpers;

// Reads an uploaded file into memory.
public static class UploadReader
{
    public static async Task<byte[]> ReadBytesAsync(IFormFile file)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    public static async Task<PhotoUpload> ReadPhotoAsync(IFormFile file)
    {
        var bytes = await ReadBytesAsync(file);
        return new PhotoUpload { Bytes = bytes, ContentType = file.ContentType };
    }
}
