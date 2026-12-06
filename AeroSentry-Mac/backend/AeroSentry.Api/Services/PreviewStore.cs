using System.Collections.Concurrent;

namespace AeroSentry.Api.Services;

// One picture of the live preview. Sequence grows with every new picture, so a viewer can tell if it has seen it.
public class PreviewFrame
{
    public byte[] Jpeg { get; set; } = Array.Empty<byte>();
    public long Sequence { get; set; }
    public DateTime AtUtc { get; set; }
}

// Holds the latest live-preview picture of each wall. One instance for the whole backend (a singleton), because the
// worker's request that stores a picture and the viewers' requests that read it are different requests.
// ConcurrentDictionary is a dictionary that is safe when several requests use it at the same time.
public class PreviewStore
{
    public const int MaxBytes = 2 * 1024 * 1024;   // one picture; the worker sends about 640 px wide, around 40 KB
    public const int MaxWalls = 200;               // stops random wall ids from filling the memory

    private readonly ConcurrentDictionary<Guid, PreviewFrame> _latest = new ConcurrentDictionary<Guid, PreviewFrame>();
    private long _sequence;

    public bool Put(Guid wallId, byte[] jpeg)
    {
        if (jpeg == null || jpeg.Length < 4 || jpeg.Length > MaxBytes)
        {
            return false;
        }

        // A JPEG starts with FF D8 and ends with FF D9. Anything else is not something a viewer can show.
        var startsRight = jpeg[0] == 0xFF && jpeg[1] == 0xD8;
        var endsRight = jpeg[jpeg.Length - 2] == 0xFF && jpeg[jpeg.Length - 1] == 0xD9;
        if (!startsRight || !endsRight)
        {
            return false;
        }

        if (!_latest.ContainsKey(wallId) && _latest.Count >= MaxWalls)
        {
            var oldest = _latest.OrderBy(p => p.Value.AtUtc).First().Key;
            _latest.TryRemove(oldest, out _);
        }

        // Interlocked.Increment adds 1 safely even when two requests arrive together.
        var frame = new PreviewFrame { Jpeg = jpeg, Sequence = Interlocked.Increment(ref _sequence), AtUtc = DateTime.UtcNow };
        _latest[wallId] = frame;
        return true;
    }

    public PreviewFrame? Get(Guid wallId)
    {
        PreviewFrame? frame;
        _latest.TryGetValue(wallId, out frame);
        return frame;
    }
}
