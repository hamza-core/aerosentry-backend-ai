using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// "Who is in this picture?" - for the admin (identify) and for every alarm.
public class FaceRecognitionService
{
    private const int MaxPhotoBytes = 10 * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly FaceClient _faceClient;
    private readonly FaceSettings _settings;
    private readonly PersonService _personService;
    private readonly ILogger<FaceRecognitionService> _logger;

    public FaceRecognitionService(AppDbContext db, AccessService access, FaceClient faceClient, FaceSettings settings,
        PersonService personService, ILogger<FaceRecognitionService> logger)
    {
        _db = db;
        _access = access;
        _faceClient = faceClient;
        _settings = settings;
        _personService = personService;
        _logger = logger;
    }

    // Every face in the picture with its best match among the enrolled people of the property.
    public async Task<IdentifyResponse> IdentifyAsync(Guid adminId, Guid propertyId, byte[] image)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
        if (image.Length == 0 || image.Length > MaxPhotoBytes)
        {
            throw new ApiException(400, "The photo must be a picture of at most 10 MB");
        }

        FaceAnalysis analysis;
        try
        {
            analysis = await _faceClient.AnalyzeAsync(image, _settings.SurveillanceDetSize);
        }
        catch (FaceRejectedException ex)
        {
            throw new ApiException(400, ex.Message);
        }
        catch (FaceException ex)
        {
            throw new ApiException(503, ex.Message);
        }

        var people = await _db.AuthorizedPeople.Where(p => p.PropertyId == propertyId).ToListAsync();
        var response = new IdentifyResponse { FaceCount = analysis.Faces.Count };

        foreach (var face in analysis.Faces)
        {
            double score;
            var best = BestMatch(people, face.Embedding, out score);
            var matched = best != null && score >= _settings.MatchThreshold;

            var result = new IdentifiedFaceDto
            {
                Box = face.Box,
                FaceWidth = face.Width,
                DetectionScore = face.DetScore,
                BestScore = Math.Round(score, 4),
                Matched = matched
            };
            if (matched)
            {
                result.Person = _personService.CopyToResponse(best!);
                result.IsAuthorized = _personService.StatusOf(best!) == PersonStatus.Authorized;
            }
            response.Faces.Add(result);
        }

        return response;
    }

    // Called when an alarm is raised. It looks for faces in the alarm picture and a few earlier ones, and decides who is
    // a TRUSTED authorized person. The strict rules:
    //   - a face counts only if it is wide enough (Face:MinRecognizeFaceWidth), and it belongs to exactly ONE person;
    //   - a person is "cleared" only if ONE enrolled, still authorized person matched them in at least
    //     Face:MinMatchingFrames different pictures, and nobody else matched them;
    //   - AllCleared is true only if EVERY person in the alarm picture is cleared.
    // frames: oldest first, the alarm picture LAST. It never throws and never stops the alarm: any problem
    // (nobody enrolled, face service off) means "nobody recognised".
    public async Task<AlarmRecognition> RecognizeForAlarmAsync(Guid propertyId, List<RecognitionFrame> frames, int targetTrackId)
    {
        var nobody = new AlarmRecognition { AllCleared = false };
        try
        {
            var everyone = await _db.AuthorizedPeople.Where(p => p.PropertyId == propertyId).ToListAsync();
            var authorized = everyone.Where(p => _personService.StatusOf(p) == PersonStatus.Authorized).ToList();
            if (authorized.Count == 0 || frames.Count == 0)
            {
                return nobody;   // nobody to compare with: no need to look at the pictures
            }

            // For every tracked person: which enrolled person matched, in which picture, how well.
            var matches = new List<FaceMatch>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));   // the alarm must not wait long

            for (var i = 0; i < frames.Count; i++)
            {
                if (frames[i].People.Count == 0)
                {
                    continue;
                }

                var analysis = await _faceClient.AnalyzeAsync(frames[i].Jpeg, _settings.SurveillanceDetSize, timeout.Token);
                AddMatches(matches, i, analysis, frames[i].People, authorized);
            }

            var cleared = FindClearedTracks(matches);

            // Everyone in the alarm picture (the last one) must be cleared, otherwise the full response stays on.
            var alarmPeople = frames[frames.Count - 1].People;
            var allCleared = alarmPeople.Count > 0 && alarmPeople.All(p => cleared.ContainsKey(p.TrackId));

            RecognizedPersonDto? target;
            cleared.TryGetValue(targetTrackId, out target);

            return new AlarmRecognition { Person = target, AllCleared = allCleared };
        }
        catch (Exception ex)
        {
            // Face recognition is an extra. It must never stop an alarm from being raised.
            _logger.LogWarning(ex, "Face recognition for an alarm was skipped");
            return nobody;
        }
    }

    // ---- helpers ----

    // One successful match: in picture number Frame, the tracked person TrackId looked like Person.
    private class FaceMatch
    {
        public int TrackId { get; set; }
        public int Frame { get; set; }
        public AuthorizedPerson Person { get; set; } = null!;
        public double Score { get; set; }
    }

    private void AddMatches(List<FaceMatch> matches, int frame, FaceAnalysis analysis, List<TrackBox> people,
        List<AuthorizedPerson> authorized)
    {
        if (analysis.ImageWidth <= 0 || analysis.ImageHeight <= 0)
        {
            return;
        }

        foreach (var face in analysis.Faces)
        {
            if (face.Width < _settings.MinRecognizeFaceWidth)
            {
                continue;
            }

            var owner = OwnerOfFace(face, analysis, people);
            if (owner == null)
            {
                continue;
            }

            double score;
            var best = BestMatch(authorized, face.Embedding, out score);
            if (best != null && score >= _settings.MatchThreshold)
            {
                matches.Add(new FaceMatch { TrackId = owner.TrackId, Frame = frame, Person = best, Score = score });
            }
        }
    }

    // Gives a face to exactly ONE person. Person boxes can overlap, and then the same face lies inside several boxes.
    // If it counted for all of them, ONE authorized person's face could clear a stranger standing next to them. So the
    // face goes to the box that contains its centre and whose head position (top middle) is nearest.
    private TrackBox? OwnerOfFace(FaceInfo face, FaceAnalysis analysis, List<TrackBox> people)
    {
        // The centre of the face, as fractions of the picture (like the person boxes).
        var faceX = (face.Box[0] + face.Box[2]) / 2.0 / analysis.ImageWidth;
        var faceY = (face.Box[1] + face.Box[3]) / 2.0 / analysis.ImageHeight;

        TrackBox? owner = null;
        var ownerDistance = double.MaxValue;

        foreach (var person in people.OrderBy(p => p.TrackId))   // an exact tie always ends the same way
        {
            var box = person.Box;
            if (box.Length != 4 || faceX < box[0] || faceX > box[2] || faceY < box[1] || faceY > box[3])
            {
                continue;
            }

            var width = Math.Max(box[2] - box[0], 1e-6);
            var height = Math.Max(box[3] - box[1], 1e-6);
            var headX = (box[0] + box[2]) / 2;
            var headY = box[1] + 0.12 * height;
            var distance = Math.Abs(faceX - headX) / width + Math.Abs(faceY - headY) / height;

            if (distance < ownerDistance)
            {
                owner = person;
                ownerDistance = distance;
            }
        }

        return owner;
    }

    private Dictionary<int, RecognizedPersonDto> FindClearedTracks(List<FaceMatch> matches)
    {
        var cleared = new Dictionary<int, RecognizedPersonDto>();

        // The different tracks (people) that had at least one match.
        var trackIds = new List<int>();
        foreach (var match in matches)
        {
            if (!trackIds.Contains(match.TrackId))
            {
                trackIds.Add(match.TrackId);
            }
        }

        foreach (var trackId in trackIds)
        {
            // Count, for this track: how many different enrolled people matched, in how many different pictures.
            var personIds = new List<Guid>();
            var frames = new List<int>();
            double scoreSum = 0;
            int matchCount = 0;
            AuthorizedPerson? person = null;
            foreach (var match in matches)
            {
                if (match.TrackId != trackId)
                {
                    continue;
                }
                if (!personIds.Contains(match.Person.Id))
                {
                    personIds.Add(match.Person.Id);
                }
                if (!frames.Contains(match.Frame))
                {
                    frames.Add(match.Frame);
                }
                if (person == null)
                {
                    person = match.Person;
                }
                scoreSum += match.Score;
                matchCount++;
            }

            if (personIds.Count != 1)
            {
                continue;   // two different people matched the same track: trust neither
            }
            if (frames.Count < _settings.MinMatchingFrames)
            {
                continue;
            }

            var recognized = new RecognizedPersonDto();
            recognized.Id = person!.Id;
            recognized.Name = person.Name;
            recognized.Category = person.Category;
            recognized.Score = Math.Round(scoreSum / matchCount, 4);
            cleared[trackId] = recognized;
        }

        return cleared;
    }

    // The most similar enrolled person (null when the list is empty).
    private AuthorizedPerson? BestMatch(List<AuthorizedPerson> people, float[] embedding, out double score)
    {
        AuthorizedPerson? best = null;
        score = 0;

        foreach (var person in people)
        {
            var similarity = FaceMath.Dot(FaceMath.FromBytes(person.MeanEmbedding), embedding);
            if (best == null || similarity > score)
            {
                best = person;
                score = similarity;
            }
        }

        return best;
    }
}
