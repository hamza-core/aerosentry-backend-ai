using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// The detection bridge. One camera picture travels like this:
//   wall lines -> ML service -> people (boxes) -> which wall cell -> on an alarm: save event + alert and push it
public class DetectionService
{
    private const int MaxFrameBytes = 5 * 1024 * 1024;
    // When the alarm picture shows nobody, look back this many analysed pictures (about one second).
    private const int LastSeenFrames = 5;

    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly MlClient _mlClient;
    private readonly DetectionSessions _sessions;
    private readonly IConfiguration _config;
    private readonly AlertService _alertService;
    private readonly FaceRecognitionService _recognitionService;
    private readonly ILogger<DetectionService> _log;

    public DetectionService(AppDbContext db, AccessService access, MlClient mlClient, DetectionSessions sessions,
        IConfiguration config, AlertService alertService, FaceRecognitionService recognitionService,
        ILogger<DetectionService> log)
    {
        _log = log;
        _db = db;
        _access = access;
        _mlClient = mlClient;
        _sessions = sessions;
        _config = config;
        _alertService = alertService;
        _recognitionService = recognitionService;
    }

    // ---- settings (appsettings.json) ----

    private double DefaultThreshold
    {
        get { return _config.GetValue<double>("Ml:Threshold", 0.5); }
    }

    // How many pictures to search for faces on an alarm: the alarm picture and some earlier ones.
    private int RecognitionFrameCount
    {
        get { return _config.GetValue<int>("Face:RecognitionFrames", 5); }
    }

    // What happens when every person at the wall is a trusted, authorized person:
    //   "SkipDrone" (default): the alert is still created, but marked AutoResponseSkipped so no drone is sent;
    //   anything else: the alert only names the person and the full response stays on (when unsure, respond).
    private bool SkipDroneForAuthorized
    {
        get
        {
            var policy = _config.GetValue<string>("Face:AuthorizedPolicy", "SkipDrone")!;
            return string.Equals(policy, "SkipDrone", StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- the real-person check (appsettings.json, section "Detection") ----
    // The person finder also puts a "person" box round a hand, an arm or a sleeve close to the camera (often with a
    // high score, 0.6 to 0.9), and a fast moving hand near the wall line can make the model raise the alarm.
    // A real human body shows a head or a shoulder and several clear joints; a hand or an arm does not.
    // So an alarm only becomes an alert when a real person was seen in the last few pictures.

    private bool RequireRealPerson
    {
        get { return _config.GetValue<bool>("Detection:RequireRealPerson", true); }
    }

    // The person finder's own score must be at least this. Kept LOW on purpose: tested on the climbing clips, real
    // climbers often score only 0.28-0.46 (half hidden by the wall) while a hand close to the camera scores 0.6-0.9.
    // The body joints below are what tell a person from a hand, not this score.
    private double MinPersonConfidence
    {
        get { return _config.GetValue<double>("Detection:MinPersonConfidence", 0.25); }
    }

    // A joint counts as "clearly visible" from this confidence.
    private double MinJointConfidence
    {
        get { return _config.GetValue<double>("Detection:MinJointConfidence", 0.5); }
    }

    // How many of the 17 joints must be clearly visible.
    private int MinVisibleJoints
    {
        get { return _config.GetValue<int>("Detection:MinVisibleJoints", 7); }
    }

    // A real person must have been seen in at least RealPersonMinFrames of the last RealPersonWindowFrames
    // analysed pictures (5 pictures = about 1 second). A window, because a climber can be half hidden by the
    // wall in the exact alarm picture. Tested on the 62 climbing test clips: 1 of the last 10 alerts every climb at the
    // same moment as before; asking for 2 made 10 alerts later (up to 2.4 s) and missed one climb.
    private int RealPersonWindowFrames
    {
        get { return _config.GetValue<int>("Detection:RealPersonWindowFrames", 10); }
    }

    private int RealPersonMinFrames
    {
        get { return _config.GetValue<int>("Detection:RealPersonMinFrames", 1); }
    }

    // ---- for the admin ----

    // Turns watching on for a wall (saved in the database) and opens the ML live session.
    public async Task<DetectionStartResponse> StartAsync(Guid adminId, Guid propertyId, Guid wallId, double? threshold)
    {
        var wall = await FindOwnedWallAsync(adminId, propertyId, wallId, false);

        double value = DefaultThreshold;
        if (threshold != null)
        {
            value = threshold.Value;
        }
        if (double.IsNaN(value) || value < 0.05 || value > 0.95)
        {
            throw new ApiException(400, "threshold must be between 0.05 and 0.95");
        }

        DetectionSession session;
        try
        {
            await CloseSessionAsync(wallId);   // start fresh: the wall's lines may have changed
            session = await OpenSessionAsync(wall, value);
        }
        catch (MlException ex)
        {
            throw ToApiError(ex);
        }

        // Only after the ML service accepted the wall: remember "this wall is being watched".
        wall.DetectionEnabled = true;
        wall.DetectionThreshold = value;
        await _db.SaveChangesAsync();

        return new DetectionStartResponse { WallId = wall.Id, Threshold = session.Threshold };
    }

    // One picture sent by the admin app.
    public async Task<DetectionFrameResponse> FrameAsync(
        Guid adminId, Guid propertyId, Guid wallId, byte[] jpeg, int frameIndex, double timestampSeconds)
    {
        var wall = await FindOwnedWallAsync(adminId, propertyId, wallId, true);
        return await ProcessFrameAsync(wall, jpeg, frameIndex, timestampSeconds);
    }

    // Turns watching off. Also works after a backend restart (the database still says "on").
    public async Task<DetectionStopResponse> StopAsync(Guid adminId, Guid propertyId, Guid wallId)
    {
        var wall = await FindOwnedWallAsync(adminId, propertyId, wallId, false);

        var session = _sessions.Remove(wallId);
        if (session == null && !wall.DetectionEnabled)
        {
            throw new ApiException(404, "No detection session is running for this wall");
        }

        wall.DetectionEnabled = false;
        await _db.SaveChangesAsync();

        // "On" in the database but no session in memory (the backend restarted): nothing more to close.
        if (session == null)
        {
            return new DetectionStopResponse();
        }

        try
        {
            var summary = await _mlClient.StopSessionAsync(session.MlSessionId);
            return new DetectionStopResponse
            {
                FramesStreamed = summary.FramesStreamed,
                AlarmCount = summary.AlarmCount,
                MaxProbability = summary.MaxProbability
            };
        }
        catch (MlSessionNotFoundException)
        {
            // The ML service already forgot it (it restarted). Our side is closed, which is what matters.
            return new DetectionStopResponse();
        }
        catch (MlException ex)
        {
            throw ToApiError(ex);
        }
    }

    // Forgets the wall's ML session. The next picture opens a new one with the wall's current lines.
    // WallService calls this when the lines change. It never fails.
    public async Task ResetSessionAsync(Guid wallId)
    {
        await CloseSessionAsync(wallId);
    }

    public async Task<DetectionEventListResponse> ListEventsAsync(
        Guid userId, string role, Guid propertyId, Guid wallId, int page, int pageSize)
    {
        if (page < 1 || page > 1_000_000 || pageSize < 1 || pageSize > 100)
        {
            throw new ApiException(400, "page must be 1 or more and pageSize from 1 to 100");
        }
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
        if (!await _db.Walls.AnyAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId))
        {
            throw new ApiException(404, "Wall not found");
        }

        var query = _db.DetectionEvents.Where(e => e.WallId == wallId);
        var total = await query.CountAsync();

        // Only the columns we need are read: each event also holds the alarm picture, which a list must not load.
        var events = await query
            .OrderByDescending(e => e.DetectedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new DetectionEventResponse
            {
                Id = e.Id,
                WallId = e.WallId,
                CellId = e.CellId,
                CellLabel = e.CellLabel,
                Probability = e.Probability,
                Threshold = e.Threshold,
                FrameNumber = e.FrameNumber,
                TimestampSeconds = e.TimestampSeconds,
                DetectedAtUtc = e.DetectedAtUtc
            })
            .ToListAsync();

        return new DetectionEventListResponse
        {
            Items = events,
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    // ---- for the camera worker (it has a machine key, not a user login) ----

    // Every wall that is switched on and whose camera is active.
    public async Task<List<WorkerJobResponse>> ListJobsAsync()
    {
        var walls = await _db.Walls
            .Include(w => w.Camera)
            .Where(w => w.DetectionEnabled && w.Camera.IsActive)
            .OrderBy(w => w.Name)
            .ToListAsync();

        var videoServer = _config.GetValue<string>("Media:RtspBase", "rtsp://localhost:8554")!.TrimEnd('/');

        var jobs = new List<WorkerJobResponse>();
        foreach (var wall in walls)
        {
            var job = new WorkerJobResponse();
            job.WallId = wall.Id;
            job.PropertyId = wall.Camera.PropertyId;
            job.WallName = wall.Name;
            job.CameraId = wall.CameraId;
            job.CameraName = wall.Camera.Name;
            job.FrameWidth = wall.FrameWidth;
            job.FrameHeight = wall.FrameHeight;
            job.Threshold = ThresholdOf(wall);
            job.MediaSourceUrl = videoServer + "/cam-" + wall.CameraId;
            job.CameraSourceUrl = BuildCameraUrl(wall.Camera);
            jobs.Add(job);
        }

        return jobs;
    }

    // One picture sent by the worker: any wall, but it must be switched on.
    public async Task<DetectionFrameResponse> WorkerFrameAsync(Guid wallId, byte[] jpeg, int frameIndex, double timestampSeconds)
    {
        var wall = await _db.Walls.Include(w => w.Camera).Include(w => w.Points).Include(w => w.Cells).ThenInclude(c => c.Corners).FirstOrDefaultAsync(w => w.Id == wallId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }
        if (!wall.DetectionEnabled)
        {
            throw new ApiException(409, "Detection is not enabled for this wall");
        }

        return await ProcessFrameAsync(wall, jpeg, frameIndex, timestampSeconds);
    }

    // ---- one picture, step by step (shared by the admin and the worker) ----

    private async Task<DetectionFrameResponse> ProcessFrameAsync(Wall wall, byte[] jpeg, int frameIndex, double timestampSeconds)
    {
        if (jpeg.Length == 0 || jpeg.Length > MaxFrameBytes)
        {
            throw new ApiException(400, "The frame must be a JPEG of at most 5 MB");
        }

        // Safety check: "NaN" and "Infinity" are accepted as numbers, but the database cannot save them.
        if (!double.IsFinite(timestampSeconds))
        {
            throw new ApiException(400, "timestampSeconds must be a number");
        }

        // 1. Ask the ML service about this picture.
        var answer = await AskModelAsync(wall, jpeg, frameIndex, timestampSeconds);
        var session = answer.Session;
        var ml = answer.Result;

        // 2. Which cell is each person in?
        var people = new List<DetectedPersonDto>();
        foreach (var mlPerson in ml.People)
        {
            people.Add(ToPerson(mlPerson, wall.Cells));
        }

        // 3. Should this picture raise an alert? Only for a real person, once per model alarm.
        var raiseAlert = DecideAlert(wall, session, ml, people);

        // 4. Keep the picture in the wall's short history. Read the earlier ones BEFORE adding this one.
        var thisFrame = new RecognitionFrame();
        thisFrame.Jpeg = jpeg;
        foreach (var person in people)
        {
            var trackBox = new TrackBox();
            trackBox.TrackId = person.TrackId;
            trackBox.Box = person.Box;
            thisFrame.People.Add(trackBox);
        }
        var earlierFrames = new List<RecognitionFrame>();
        var justBefore = new List<RecognitionFrame>();
        if (raiseAlert)
        {
            earlierFrames = session.Earlier(RecognitionFrameCount - 1);
            justBefore = session.NewestFirst(LastSeenFrames);
        }
        session.Remember(thisFrame);

        // The alarm counts as "on" only while it is a confirmed one (an alert was made for it).
        var response = new DetectionFrameResponse
        {
            FramesStreamed = ml.FramesStreamed,
            Probability = ml.LatestProbability,
            AlarmActive = ml.AlarmActive && session.AlertedThisAlarm,
            AlarmRaised = raiseAlert,
            People = people
        };

        // 5. A new confirmed alarm: save it and tell the apps.
        if (raiseAlert)
        {
            var cell = FindIntruderCell(people, justBefore, wall.Cells);

            var detection = new DetectionEvent();
            detection.WallId = wall.Id;
            detection.Probability = ml.LatestProbability;
            detection.Threshold = session.Threshold;
            detection.FrameNumber = ml.FramesStreamed;
            detection.TimestampSeconds = timestampSeconds;
            detection.MlSessionId = session.MlSessionId;
            detection.AlarmSnapshot = jpeg;   // so a guard can SEE who it is (alerts/get-snapshot)
            if (cell != null)
            {
                detection.CellId = cell.Id;
                detection.CellLabel = cell.Label;
            }
            _db.DetectionEvents.Add(detection);

            var pictures = new List<RecognitionFrame>(earlierFrames);
            pictures.Add(thisFrame);
            await RaiseAlertAsync(wall, detection, people, pictures, response);
        }

        return response;
    }

    // The model's alarm stays on for a while after it starts. We make ONE alert per alarm, on the first picture where
    // the alarm is on AND a real person was seen recently. An alarm caused only by a hand or an arm is ignored.
    private bool DecideAlert(Wall wall, DetectionSession session, MlFrameResult ml, List<DetectedPersonDto> people)
    {
        var realPersonNow = false;
        foreach (var person in people)
        {
            if (person.IsRealPerson)
            {
                realPersonNow = true;
            }
        }
        session.RememberRealPerson(realPersonNow);

        if (!ml.AlarmActive)
        {
            // The alarm is over: the next one starts fresh.
            session.AlertedThisAlarm = false;
            session.IgnoredThisAlarm = false;
            return false;
        }
        if (session.AlertedThisAlarm)
        {
            return false;     // this alarm already has its alert
        }

        if (RequireRealPerson && session.RealPersonCount(RealPersonWindowFrames) < RealPersonMinFrames)
        {
            if (!session.IgnoredThisAlarm)
            {
                session.IgnoredThisAlarm = true;
                _log.LogWarning("Wall '{Wall}': the model raised an alarm (probability {Probability:0.00}) but no real person " +
                                "was seen, only a hand, an arm or nothing. No alert was made.", wall.Name, ml.LatestProbability);
            }
            return false;
        }

        session.AlertedThisAlarm = true;
        return true;
    }

    // Does this box look like a real human body, or only a hand / an arm / a sleeve?
    // Joint numbers (COCO): 0 nose, 1-2 eyes, 3-4 ears, 5-6 shoulders, 7-8 elbows, 9-10 wrists, 11-12 hips,
    // 13-14 knees, 15-16 ankles.
    private bool LooksLikeRealPerson(MlPerson person, out int visibleJoints)
    {
        visibleJoints = 0;
        var head = false;
        var shoulder = false;

        for (var i = 0; i < person.Keypoints.Count; i++)
        {
            var joint = person.Keypoints[i];
            if (joint.Length < 3 || joint[2] < MinJointConfidence)
            {
                continue;
            }
            visibleJoints++;
            if (i <= 4)
            {
                head = true;
            }
            if (i == 5 || i == 6)
            {
                shoulder = true;
            }
        }

        if (person.Confidence < MinPersonConfidence)
        {
            return false;
        }
        if (!head && !shoulder)
        {
            return false;     // no head and no shoulder: a hand, an arm, a leg
        }
        return visibleJoints >= MinVisibleJoints;
    }

    // What the ML service answered, and in which session.
    private class ModelAnswer
    {
        public DetectionSession Session { get; set; } = null!;
        public MlFrameResult Result { get; set; } = null!;
    }

    // Sends the picture to the wall's ML session. ML problems become 400 or 503.
    private async Task<ModelAnswer> AskModelAsync(
        Wall wall, byte[] jpeg, int frameIndex, double timestampSeconds)
    {
        try
        {
            // No session yet (first picture, or the backend restarted): open one.
            var session = _sessions.Get(wall.Id);
            if (session == null)
            {
                session = await OpenSessionAsync(wall, ThresholdOf(wall));
            }

            // The gate lets only ONE picture at a time into a session (the model needs them in order).
            // Keep the gate we took: after a restart `session` becomes a new one with a different gate.
            var gate = session.Gate;
            await gate.WaitAsync();
            try
            {
                try
                {
                    var result = await _mlClient.SendFrameAsync(session.MlSessionId, jpeg, frameIndex, timestampSeconds);
                    return new ModelAnswer { Session = session, Result = result };
                }
                catch (MlSessionNotFoundException)
                {
                    // The ML service restarted and forgot the session: open a new one and try once more.
                    _sessions.Remove(wall.Id);
                    session = await OpenSessionAsync(wall, session.Threshold);
                    var result = await _mlClient.SendFrameAsync(session.MlSessionId, jpeg, frameIndex, timestampSeconds);
                    return new ModelAnswer { Session = session, Result = result };
                }
            }
            finally
            {
                gate.Release();
            }
        }
        catch (MlException ex)
        {
            throw ToApiError(ex);
        }
    }

    // The model says "someone is intruding", not who. Take the most confident person who stands inside a cell.
    private WallCell? FindIntruderCell(
        List<DetectedPersonDto> people, List<RecognitionFrame> justBefore, List<WallCell> cells)
    {
        var intruder = MostConfidentInACell(people);
        if (intruder != null)
        {
            return cells.First(c => c.Label == intruder.CellLabel);
        }

        // Someone with a good box who is outside every cell stays "outside".
        if (people.Any(p => CellLocator.IsUsableBox(p.Box)))
        {
            return null;
        }

        // The model judges the last few seconds, so it can raise the alarm on a picture where the person finder sees
        // nobody (a climber half hidden by the wall). The person is then where we last saw them, a moment ago.
        return LastSeenCell(justBefore, cells);
    }

    // The intruder: the most confident REAL person standing in a cell (a hand box is only used if there is no real person).
    private DetectedPersonDto? MostConfidentInACell(List<DetectedPersonDto> people)
    {
        var realPerson = people.Where(p => p.CellLabel != null && p.IsRealPerson).OrderByDescending(p => p.Confidence).FirstOrDefault();
        if (realPerson != null)
        {
            return realPerson;
        }
        return people.Where(p => p.CellLabel != null).OrderByDescending(p => p.Confidence).FirstOrDefault();
    }

    // The cell in the most recent earlier picture that had a person with a usable box.
    private WallCell? LastSeenCell(List<RecognitionFrame> newestFirst, List<WallCell> cells)
    {
        foreach (var frame in newestFirst)
        {
            var usable = frame.People.Where(p => CellLocator.IsUsableBox(p.Box)).ToList();
            if (usable.Count == 0)
            {
                continue;
            }

            foreach (var person in usable)
            {
                var cell = FindCellAtFeet(cells, person.Box);
                if (cell != null)
                {
                    return cell;
                }
            }
            return null;   // those people were all outside the cells
        }

        return null;
    }

    // Foot point = the bottom-centre of the box [left, top, right, bottom].
    private WallCell? FindCellAtFeet(List<WallCell> cells, double[] box)
    {
        return CellLocator.Find(cells, (box[0] + box[2]) / 2, box[3]);
    }

    private async Task RaiseAlertAsync(Wall wall, DetectionEvent detection, List<DetectedPersonDto> people,
        List<RecognitionFrame> pictures, DetectionFrameResponse response)
    {
        // Is everyone at the wall a trusted, authorized person? Strict rules (see FaceRecognitionService). Faces at a
        // wall camera are often too small: then nobody is recognised and the full response stays on.
        var target = MostConfidentInACell(people);
        if (target == null)
        {
            target = people.OrderByDescending(p => p.Confidence).FirstOrDefault();
        }

        var recognition = new AlarmRecognition { AllCleared = false };
        if (target != null)
        {
            recognition = await _recognitionService.RecognizeForAlarmAsync(wall.Camera.PropertyId, pictures, target.TrackId);
        }

        // The alert is ALWAYS created. Recognition only names the person, and (policy SkipDrone) marks that no
        // drone is to be sent. A guard then looks at the picture and confirms.
        var skipDrone = SkipDroneForAuthorized && recognition.AllCleared && recognition.Person != null;

        // Saves the event AND its alert together, then pushes the alert to the apps.
        var alert = await _alertService.CreateForDetectionAsync(detection, recognition.Person, skipDrone);

        response.EventId = detection.Id;
        response.CellLabel = detection.CellLabel;
        response.AlertId = alert.Id;
        response.IncidentCode = alert.IncidentCode;
        response.RecognizedPerson = alert.RecognizedPerson;
        response.AutoResponseSkipped = alert.AutoResponseSkipped;
    }

    // ---- helpers ----

    // The wall's own alarm level, or the default one when the wall has none.
    private double ThresholdOf(Wall wall)
    {
        if (wall.DetectionThreshold != null)
        {
            return wall.DetectionThreshold.Value;
        }
        return DefaultThreshold;
    }

    private async Task<Wall> FindOwnedWallAsync(Guid adminId, Guid propertyId, Guid wallId, bool withCells)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }

        IQueryable<Wall> query = _db.Walls.Include(w => w.Camera).Include(w => w.Points);
        if (withCells)
        {
            query = query.Include(w => w.Cells).ThenInclude(c => c.Corners);
        }

        var wall = await query.FirstOrDefaultAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }

        return wall;
    }

    private async Task<DetectionSession> OpenSessionAsync(Wall wall, double threshold)
    {
        var top = wall.GetLine(true);
        var bottom = wall.GetLine(false);

        var mlSessionId = await _mlClient.StartSessionAsync(top, bottom, wall.FrameWidth, wall.FrameHeight, threshold);

        var session = new DetectionSession { MlSessionId = mlSessionId, Threshold = threshold };
        _sessions.Set(wall.Id, session);
        return session;
    }

    // Forget our session and tell the ML service. If the ML service has a problem, that is fine.
    private async Task CloseSessionAsync(Guid wallId)
    {
        var old = _sessions.Remove(wallId);
        if (old == null)
        {
            return;
        }

        try
        {
            await _mlClient.StopSessionAsync(old.MlSessionId);
        }
        catch (MlException)
        {
        }
    }

    // "The ML service did not like the request" = 400. "It is off or broken" = 503.
    private ApiException ToApiError(MlException ex)
    {
        if (ex is MlRejectedException)
        {
            return new ApiException(400, ex.Message);
        }
        return new ApiException(503, ex.Message);
    }

    // The camera's own address with its login, e.g. rtsp://user:pass@192.168.1.20:554/stream1
    // A phone camera app sends pictures over http (/video) and H.264 video over rtsp (the paths ending in .sdp).
    // Rtsp and Onvif cameras are always read over rtsp. (Same rule as in MediaMtxConfigService.)
    private string BuildCameraUrl(Camera camera)
    {
        var isPhonePictureStream = camera.SourceType == "MobileApp" &&
            !camera.StreamPath.EndsWith(".sdp", StringComparison.OrdinalIgnoreCase);
        var scheme = "rtsp";
        if (isPhonePictureStream)
        {
            scheme = "http";
        }

        var login = "";
        if (camera.Username != null)
        {
            login = Uri.EscapeDataString(camera.Username);
            if (camera.Password != null)
            {
                login += ":" + Uri.EscapeDataString(camera.Password);
            }
            login += "@";
        }

        return $"{scheme}://{login}{camera.Host}:{camera.Port}{camera.StreamPath}";
    }

    private DetectedPersonDto ToPerson(MlPerson person, List<WallCell> cells)
    {
        var box = person.Box;   // [left, top, right, bottom]

        WallCell? cell = null;
        if (CellLocator.IsUsableBox(box))
        {
            cell = FindCellAtFeet(cells, box);
        }

        var result = new DetectedPersonDto();
        result.TrackId = person.TrackId;
        result.Box = box;
        result.Confidence = person.Confidence;
        result.FootX = (box[0] + box[2]) / 2;
        result.FootY = box[3];
        if (cell != null)
        {
            result.CellLabel = cell.Label;
        }

        int visibleJoints;
        result.IsRealPerson = LooksLikeRealPerson(person, out visibleJoints);
        result.VisibleJoints = visibleJoints;
        return result;
    }
}
