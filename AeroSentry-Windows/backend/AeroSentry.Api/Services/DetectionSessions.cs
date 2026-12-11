using AeroSentry.Api.DTOs;
using System.Collections.Concurrent;

namespace AeroSentry.Api.Services;

public class DetectionSession
{
    public string MlSessionId { get; set; } = string.Empty;
    public double Threshold { get; set; }

    // The ML session keeps per-camera tracking state, so frames of one wall must go in one at a time.
    public SemaphoreSlim Gate { get; } = new(1, 1);

    // The last few pictures of this wall with the people found in them (about 2 seconds). On an alarm the faces are looked for in
    // several of them, because the person may be facing away in the exact alarm frame. Lost when the session is reset.
    private readonly List<RecognitionFrame> _recent = new List<RecognitionFrame>();
    private readonly object _recentLock = new object();
    private const int MaxRecent = 12;

    // For each of the last analysed pictures: was a real person (not only a hand or an arm) in it? Newest last.
    private readonly List<bool> _realPerson = new List<bool>();
    private const int MaxRealPersonHistory = 50;

    // The ML alarm stays on for a while. These say whether we already made an alert for the CURRENT alarm,
    // and whether we already logged that it was ignored (so the log says it once, not 5 times a second).
    public bool AlertedThisAlarm { get; set; }
    public bool IgnoredThisAlarm { get; set; }

    public void RememberRealPerson(bool seen)
    {
        lock (_recentLock)
        {
            _realPerson.Add(seen);
            if (_realPerson.Count > MaxRealPersonHistory)
            {
                _realPerson.RemoveAt(0);
            }
        }
    }

    // In how many of the last `pictures` analysed pictures was a real person?
    public int RealPersonCount(int pictures)
    {
        lock (_recentLock)
        {
            var count = 0;
            var start = Math.Max(0, _realPerson.Count - pictures);
            for (var i = start; i < _realPerson.Count; i++)
            {
                if (_realPerson[i])
                {
                    count++;
                }
            }
            return count;
        }
    }

    public void Remember(RecognitionFrame frame)
    {
        lock (_recentLock)
        {
            _recent.Add(frame);
            if (_recent.Count > MaxRecent)
                _recent.RemoveAt(0);
        }
    }

    // The last `count` pictures before now, NEWEST first.
    public List<RecognitionFrame> NewestFirst(int count)
    {
        lock (_recentLock)
        {
            var list = new List<RecognitionFrame>(_recent);
            list.Reverse();
            return list.Take(count).ToList();
        }
    }

    // Up to `count` earlier pictures spread evenly over the history (so they show different moments), oldest first.
    public List<RecognitionFrame> Earlier(int count)
    {
        lock (_recentLock)
        {
            if (count <= 0 || _recent.Count == 0)
            {
                return new List<RecognitionFrame>();
            }
            if (_recent.Count <= count)
            {
                return _recent.ToList();
            }

            var picked = new List<RecognitionFrame>();
            for (var i = 0; i < count; i++)
            {
                var index = _recent.Count - 1;
                if (count > 1)
                {
                    index = (int)Math.Round(i * (_recent.Count - 1) / (double)(count - 1));
                }
                picked.Add(_recent[index]);
            }
            return picked;
        }
    }
}

// Which ML session belongs to which wall. One instance for the whole app (singleton), held in memory:
// like the ML service's own sessions, it is empty after a restart (DetectionService re-opens on demand).
public class DetectionSessions
{
    private readonly ConcurrentDictionary<Guid, DetectionSession> _byWall = new ConcurrentDictionary<Guid, DetectionSession>();

    public DetectionSession? Get(Guid wallId)
    {
        DetectionSession? session;
        _byWall.TryGetValue(wallId, out session);
        return session;
    }

    public void Set(Guid wallId, DetectionSession session)
    {
        _byWall[wallId] = session;
    }

    public DetectionSession? Remove(Guid wallId)
    {
        DetectionSession? session;
        _byWall.TryRemove(wallId, out session);
        return session;
    }
}
