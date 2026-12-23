using System.Data;
using Microsoft.Data.SqlClient;
using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Adding a new authorized person: from three photos, from a video, or from the live capture screen.
// The face service only turns a picture into numbers. The rules are decided here, and every way of enrolling
// must pass the same three:  1. a clear, big enough face   2. the same person in every picture
//                            3. not already enrolled at this property
public class FaceEnrollmentService
{
    private const int MaxPhotoBytes = 10 * 1024 * 1024;
    private const int MaxVideoBytes = 100 * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly FaceClient _faceClient;
    private readonly FaceSettings _settings;
    private readonly PersonService _personService;
    private readonly ILogger<FaceEnrollmentService> _logger;

    public FaceEnrollmentService(AppDbContext db, AccessService access, FaceClient faceClient, FaceSettings settings,
        PersonService personService, ILogger<FaceEnrollmentService> logger)
    {
        _db = db;
        _access = access;
        _faceClient = faceClient;
        _settings = settings;
        _personService = personService;
        _logger = logger;
    }

    // ---- 1. three photos: front, left, right ----

    public async Task<PersonResponse> EnrollFromPhotosAsync(
        Guid adminId, Guid propertyId, EnrollPersonRequest request, PhotoUpload front, PhotoUpload left, PhotoUpload right)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var angles = new string[] { PersonAngle.Front, PersonAngle.Left, PersonAngle.Right };
        var uploads = new PhotoUpload[] { front, left, right };
        var vectors = new List<float[]>();
        var photos = new List<PersonPhoto>();

        // Each photo must show exactly one face, big enough.
        for (var i = 0; i < uploads.Length; i++)
        {
            var angle = angles[i];
            var upload = uploads[i];
            if (upload.Bytes.Length == 0 || upload.Bytes.Length > MaxPhotoBytes)
            {
                throw new ApiException(400, $"The {angle} photo must be a picture of at most 10 MB");
            }

            FaceAnalysis analysis;
            try
            {
                analysis = await _faceClient.AnalyzeAsync(upload.Bytes);
            }
            catch (FaceRejectedException ex)
            {
                throw new ApiException(400, $"The {angle} photo: {ex.Message}");
            }
            catch (FaceException ex)
            {
                throw new ApiException(503, ex.Message);
            }

            var problem = JudgePhoto(analysis);
            if (problem != null)
            {
                throw new ApiException(400, $"The {angle} photo: {problem}");
            }

            var face = analysis.Faces[0];
            vectors.Add(face.Embedding);
            var photo = new PersonPhoto();
            photo.Angle = angle;
            photo.ContentType = "image/jpeg";
            if (!string.IsNullOrWhiteSpace(upload.ContentType))
            {
                photo.ContentType = upload.ContentType;
            }
            photo.Image = upload.Bytes;
            photo.Embedding = FaceMath.ToBytes(face.Embedding);
            photo.FaceWidth = face.Width;
            photos.Add(photo);
        }

        CheckSamePerson(vectors, angles, "photos");

        // The face profile is the average of the three faces.
        var mean = FaceMath.MeanNormalized(vectors);
        await CheckNotEnrolledAsync(propertyId, mean);

        var person = await SavePersonAsync(propertyId, request.Name, request.Category, request.Phone,
            request.ValidUntil, request.Note, mean, photos);
        return _personService.CopyToResponse(person);
    }

    // ---- 2. one video of the head turning ----
    // The app records 10 to 20 seconds while it tells the person to look straight, turn left, turn right, tilt up and
    // tilt down. The face service returns the sharpest frame of each head position. Front, left and right are required
    // (turning both ways shows a live person: a photo cannot do it). Up and down are kept when found.
    public async Task<PersonResponse> EnrollFromVideoAsync(
        Guid adminId, Guid propertyId, EnrollPersonVideoRequest request, PhotoUpload video)
    {
        await CheckOwnsAsync(adminId, propertyId);
        CheckVideoSize(video);

        FaceVideoAnalysis analysis;
        try
        {
            analysis = await _faceClient.AnalyzeVideoAsync(video.Bytes);
        }
        catch (FaceRejectedException ex)
        {
            throw new ApiException(400, $"The video: {ex.Message}");
        }
        catch (FaceException ex)
        {
            throw new ApiException(503, ex.Message);
        }

        // The head positions the profile needs must be there.
        if (!HasPose(analysis, "front"))
        {
            throw new ApiException(400,
                "No clear face looking at the camera was found in the video. Record it again in good light with only one face in view");
        }
        if (!HasPose(analysis, "left") || !HasPose(analysis, "right"))
        {
            throw new ApiException(400,
                "The video does not show the head turning to both sides. Record it again and turn slowly when asked");
        }

        var angles = new List<string>();
        var vectors = new List<float[]>();
        var photos = new List<PersonPhoto>();
        foreach (var pose in analysis.Poses)
        {
            var angle = AngleName(pose.Pose);
            if (pose.FaceWidth < _settings.MinEnrollFaceWidth)
            {
                throw new ApiException(400,
                    $"The {angle} picture: the face is only {pose.FaceWidth} px wide, it must be at least {_settings.MinEnrollFaceWidth} px. Hold the phone closer");
            }

            angles.Add(angle);
            vectors.Add(pose.Embedding);
            photos.Add(new PersonPhoto
            {
                Angle = angle,
                ContentType = "image/jpeg",
                Image = Convert.FromBase64String(pose.JpegBase64),
                Embedding = FaceMath.ToBytes(pose.Embedding),
                FaceWidth = pose.FaceWidth
            });
        }

        CheckSamePerson(vectors, angles.ToArray(), "pictures");

        var mean = FaceMath.MeanNormalized(vectors);
        await CheckNotEnrolledAsync(propertyId, mean);

        var person = await SavePersonAsync(propertyId, request.Name, request.Category, request.Phone,
            request.ValidUntil, request.Note, mean, photos);
        return _personService.CopyToResponse(person);
    }

    // ---- 3. thirty frames, from a video or from the live capture screen ----

    // Like the learning script enroll_user.py: 30 frames with one large enough face; the face profile is their average.
    // Nothing here proves a LIVE person is in front of the camera.
    public async Task<PersonResponse> EnrollFromVideoFramesAsync(
        Guid adminId, Guid propertyId, EnrollPersonVideoRequest request, PhotoUpload video)
    {
        await CheckOwnsAsync(adminId, propertyId);
        CheckVideoSize(video);

        FaceEnrollmentFrames found;
        try
        {
            found = await _faceClient.EnrollmentFramesAsync(video.Bytes);
        }
        catch (FaceRejectedException ex)
        {
            throw new ApiException(400, $"The video: {ex.Message}");
        }
        catch (FaceException ex)
        {
            throw new ApiException(503, ex.Message);
        }

        return await SaveFramesAsync(propertyId, request.Name, request.Category, request.Phone, request.ValidUntil,
            request.Note, found, $"in {found.SecondsUsed:0} seconds of video", "Record again, about 20 seconds");
    }

    // One live picture from the capture screen. Saves nothing.
    public async Task<FaceEnrollmentCheck> CheckFrameAsync(Guid adminId, Guid propertyId, byte[] image)
    {
        await CheckOwnsAsync(adminId, propertyId);
        if (image.Length == 0 || image.Length > MaxPhotoBytes)
        {
            throw new ApiException(400, "The picture must be at most 10 MB");
        }

        try
        {
            return await _faceClient.EnrollmentCheckAsync(image);
        }
        catch (FaceRejectedException ex)
        {
            throw new ApiException(400, ex.Message);
        }
        catch (FaceException ex)
        {
            throw new ApiException(503, ex.Message);
        }
    }

    // The pictures the capture screen collected. The face service judges every one again and keeps the 30 sharpest.
    public async Task<PersonResponse> EnrollFromCapturedAsync(
        Guid adminId, Guid propertyId, EnrollPersonImagesRequest request, List<PhotoUpload> images)
    {
        await CheckOwnsAsync(adminId, propertyId);

        if (images.Count < 30 || images.Count > 60 ||
            images.Any(i => i.Bytes.Length == 0 || i.Bytes.Length > MaxPhotoBytes))
        {
            throw new ApiException(400, "The face capture was incomplete or too large. Capture again");
        }

        FaceEnrollmentFrames found;
        try
        {
            var imageBytes = new List<byte[]>();
            foreach (var image in images)
            {
                imageBytes.Add(image.Bytes);
            }
            found = await _faceClient.EnrollmentImagesAsync(imageBytes);
        }
        catch (FaceRejectedException ex)
        {
            throw new ApiException(400, ex.Message);
        }
        catch (FaceException ex)
        {
            throw new ApiException(503, ex.Message);
        }

        return await SaveFramesAsync(propertyId, request.Name, request.Category, request.Phone, request.ValidUntil,
            request.Note, found, "among the captured pictures", "Capture again");
    }

    // For the app to check each photo as it is taken: exactly one face, big enough?
    public async Task<PhotoCheckResponse> CheckPhotoAsync(Guid adminId, Guid propertyId, byte[] image)
    {
        await CheckOwnsAsync(adminId, propertyId);
        if (image.Length == 0 || image.Length > MaxPhotoBytes)
        {
            throw new ApiException(400, "The photo must be a picture of at most 10 MB");
        }

        FaceAnalysis analysis;
        try
        {
            analysis = await _faceClient.AnalyzeAsync(image);
        }
        catch (FaceRejectedException ex)
        {
            throw new ApiException(400, ex.Message);
        }
        catch (FaceException ex)
        {
            throw new ApiException(503, ex.Message);
        }

        var problem = JudgePhoto(analysis);
        var result = new PhotoCheckResponse();
        result.Ok = problem == null;
        result.FaceCount = analysis.Faces.Count;
        result.FaceWidth = 0;
        if (analysis.Faces.Count == 1)
        {
            result.FaceWidth = analysis.Faces[0].Width;
        }
        result.Message = "Good photo";
        if (problem != null)
        {
            result.Message = problem;
        }
        return result;
    }

    // ---- the rules and the save ----

    // Both frame enrolments end here. `where` and `again` only change the wording of the messages.
    private async Task<PersonResponse> SaveFramesAsync(
        Guid propertyId, string name, string category, string? phone, DateOnly? validUntil, string? note,
        FaceEnrollmentFrames found, string where, string again)
    {
        // All the frames, or say what to do. (The numbers go to the log, not to the person in front of the camera.)
        if (found.Frames.Count < found.Wanted)
        {
            _logger.LogInformation("Enrolment refused: {Good} of {Wanted} good frames {Where} (no face {NoFace}, many faces {Many}, too small {Small})",
                found.Frames.Count, found.Wanted, where, found.NoFace, found.ManyFaces, found.TooSmall);

            var why = "The face was not seen clearly enough";
            if (found.ManyFaces > Math.Max(found.NoFace, found.TooSmall))
            {
                why = "More than one face was in the picture";
            }
            else if (found.TooSmall > found.NoFace)
            {
                why = "The face was too far from the camera";
            }

            throw new ApiException(400, $"{why}. {again}: one person only, close to the camera, in good light, looking at it");
        }

        // The same person in every frame. Every frame is compared with EVERY other one. Comparing only with the average
        // is not enough: with two people the average is a blend, and each is close enough to the blend (found by testing).
        for (var i = 0; i < found.Frames.Count; i++)
        {
            for (var j = i + 1; j < found.Frames.Count; j++)
            {
                if (!LooksLikeSamePerson(found.Frames[i].Embedding, found.Frames[j].Embedding))
                {
                    throw new ApiException(400,
                        "The face changed too much during the capture, or a second person appeared. Try again: one person only, turning the head only a little");
                }
            }
        }

        await CheckNotEnrolledAsync(propertyId, found.MeanEmbedding);

        var photos = new List<PersonPhoto>();
        for (var i = 0; i < found.Frames.Count; i++)
        {
            var frame = found.Frames[i];
            photos.Add(new PersonPhoto
            {
                Angle = PersonAngle.Frame(i + 1),
                ContentType = "image/jpeg",
                Image = Convert.FromBase64String(frame.JpegBase64),
                Embedding = FaceMath.ToBytes(frame.Embedding),
                FaceWidth = frame.FaceWidth
            });
        }

        var person = await SavePersonAsync(propertyId, name, category, phone, validUntil, note, found.MeanEmbedding, photos);

        var response = _personService.CopyToResponse(person);
        response.PhotoAngles = new List<string>();
        foreach (var photo in person.Photos)
        {
            response.PhotoAngles.Add(photo.Angle);
        }
        return response;
    }

    private async Task<AuthorizedPerson> SavePersonAsync(
        Guid propertyId, string name, string category, string? phone, DateOnly? validUntil, string? note,
        float[] mean, List<PersonPhoto> photos)
    {
        var person = new AuthorizedPerson
        {
            PropertyId = propertyId,
            Name = name.Trim(),
            Phone = _personService.EmptyToNull(phone),
            Category = category,
            ValidUntil = validUntil,
            Note = _personService.EmptyToNull(note),
            MeanEmbedding = FaceMath.ToBytes(mean),
            Photos = photos
        };

        person.Id = Guid.NewGuid();
        using var samples = new DataTable();
        samples.Columns.Add("Id", typeof(Guid));
        samples.Columns.Add("Angle", typeof(string));
        samples.Columns.Add("ContentType", typeof(string));
        samples.Columns.Add("Image", typeof(byte[]));
        samples.Columns.Add("Embedding", typeof(byte[]));
        samples.Columns.Add("FaceWidth", typeof(int));
        foreach (var photo in photos)
        {
            photo.Id = Guid.NewGuid();
            photo.PersonId = person.Id;
            samples.Rows.Add(photo.Id, photo.Angle, photo.ContentType, photo.Image, photo.Embedding, photo.FaceWidth);
        }

        var sampleParameter = new SqlParameter("@samples", SqlDbType.Structured)
        {
            TypeName = "dbo.EnrollmentSamples",
            Value = samples
        };
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.EnrollPerson {person.Id}, {propertyId}, {person.Name}, {category}, {person.Phone}, {validUntil?.ToDateTime(TimeOnly.MinValue)}, {note}, {person.EnrolledAtUtc}, {person.MeanEmbedding}, {sampleParameter}");
        return person;
    }

    private async Task CheckOwnsAsync(Guid adminId, Guid propertyId)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
    }

    private void CheckVideoSize(PhotoUpload video)
    {
        if (video.Bytes.Length == 0 || video.Bytes.Length > MaxVideoBytes)
        {
            throw new ApiException(400, "The video must be at most 100 MB");
        }
    }

    // Null when the photo is fine, otherwise what is wrong with it.
    private string? JudgePhoto(FaceAnalysis analysis)
    {
        if (analysis.Faces.Count == 0)
        {
            return "no face was found";
        }
        if (analysis.Faces.Count > 1)
        {
            return $"it must show exactly one face (found {analysis.Faces.Count})";
        }

        var width = analysis.Faces[0].Width;
        if (width < _settings.MinEnrollFaceWidth)
        {
            return $"the face is too small ({width} px wide, at least {_settings.MinEnrollFaceWidth} px needed): move closer";
        }

        return null;
    }

    private bool LooksLikeSamePerson(float[] first, float[] second)
    {
        return FaceMath.Dot(first, second) >= _settings.MinPhotoSimilarity;
    }

    private void CheckSamePerson(List<float[]> vectors, string[] angles, string what)
    {
        for (var i = 0; i < vectors.Count; i++)
        {
            for (var j = i + 1; j < vectors.Count; j++)
            {
                if (!LooksLikeSamePerson(vectors[i], vectors[j]))
                {
                    throw new ApiException(400, $"The {angles[i]} and {angles[j]} {what} do not look like the same person");
                }
            }
        }
    }

    // Looks at everyone of the property (also disabled or expired), so a person never exists twice.
    private async Task CheckNotEnrolledAsync(Guid propertyId, float[] mean)
    {
        var people = await _db.AuthorizedPeople.Where(p => p.PropertyId == propertyId).ToListAsync();
        foreach (var other in people)
        {
            if (FaceMath.Dot(mean, FaceMath.FromBytes(other.MeanEmbedding)) >= _settings.MatchThreshold)
            {
                throw new ApiException(409, $"This face is already enrolled as '{other.Name}'");
            }
        }
    }

    private bool HasPose(FaceVideoAnalysis analysis, string name)
    {
        return analysis.Poses.Any(p => p.Pose.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    // The face service says "front"; the database stores "Front".
    private string AngleName(string pose)
    {
        return PersonAngle.Any.First(a => a.Equals(pose, StringComparison.OrdinalIgnoreCase));
    }
}
