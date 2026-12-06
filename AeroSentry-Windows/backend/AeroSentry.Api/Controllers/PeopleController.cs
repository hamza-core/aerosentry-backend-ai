using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

// Authorized people: faces that are NOT treated as intruders. Faces are biometric data, so every function
// here is for admins only, and only for their own properties.
//   PersonService           = the saved people (list, change, remove)
//   FaceEnrollmentService   = adding a new person from photos, a video or the live capture
//   FaceRecognitionService  = who is in a picture
[Route("api/v1/people")]
[Authorize(Roles = "Admin")]
public class PeopleController : BaseController
{
    private readonly PersonService _personService;
    private readonly FaceEnrollmentService _enrollmentService;
    private readonly FaceRecognitionService _recognitionService;

    public PeopleController(PersonService personService, FaceEnrollmentService enrollmentService,
        FaceRecognitionService recognitionService)
    {
        _personService = personService;
        _enrollmentService = enrollmentService;
        _recognitionService = recognitionService;
    }

    // POST /api/v1/people/enroll?propertyId=...
    // multipart/form-data: name, category (Resident|Visitor|Guard|Other), optional phone, validUntil (2026-10-31), note,
    // and three picture files: front, left, right (each must show exactly one face).
    [HttpPost("enroll")]
    [RequestSizeLimit(60_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 60_000_000)]
    public async Task<IActionResult> Enroll(Guid propertyId, [FromForm] EnrollPersonRequest request)
    {
        var front = await UploadReader.ReadPhotoAsync(request.Front);
        var left = await UploadReader.ReadPhotoAsync(request.Left);
        var right = await UploadReader.ReadPhotoAsync(request.Right);

        var person = await _enrollmentService.EnrollFromPhotosAsync(CallerId, propertyId, request, front, left, right);
        return StatusCode(201, person);
    }

    // POST /api/v1/people/enroll-video?propertyId=...
    // multipart/form-data: the same details, and ONE video file (10 to 20 seconds of a person looking straight, left,
    // right, up and down). The face service picks the sharpest picture of each pose; front, left and right are required.
    [HttpPost("enroll-video")]
    [RequestSizeLimit(110_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 110_000_000)]
    public async Task<IActionResult> EnrollVideo(Guid propertyId, [FromForm] EnrollPersonVideoRequest request)
    {
        var video = await UploadReader.ReadPhotoAsync(request.Video);
        var person = await _enrollmentService.EnrollFromVideoAsync(CallerId, propertyId, request, video);
        return StatusCode(201, person);
    }

    // POST /api/v1/people/enroll-frames?propertyId=...
    // multipart/form-data: the same fields as enroll-video. ONE video of about 20 seconds of one person facing the camera.
    // 30 pictures with one big enough face are used, and the face profile is the average of the 30.
    [HttpPost("enroll-frames")]
    [RequestSizeLimit(110_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 110_000_000)]
    public async Task<IActionResult> EnrollFrames(Guid propertyId, [FromForm] EnrollPersonVideoRequest request)
    {
        var video = await UploadReader.ReadPhotoAsync(request.Video);
        var person = await _enrollmentService.EnrollFromVideoFramesAsync(CallerId, propertyId, request, video);
        return StatusCode(201, person);
    }

    // POST /api/v1/people/check-frame?propertyId=...      multipart: image   (the live capture screen, a few times a second)
    [HttpPost("check-frame")]
    public async Task<IActionResult> CheckFrame(Guid propertyId, IFormFile image)
    {
        var bytes = await UploadReader.ReadBytesAsync(image);
        var check = await _enrollmentService.CheckFrameAsync(CallerId, propertyId, bytes);
        return Ok(check);
    }

    // POST /api/v1/people/enroll-captured?propertyId=...
    // multipart: name, category, optional phone, validUntil, note, and 30 to 60 files named "frames".
    [HttpPost("enroll-captured")]
    [RequestSizeLimit(60_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 60_000_000)]
    public async Task<IActionResult> EnrollCaptured(Guid propertyId, [FromForm] EnrollPersonImagesRequest request)
    {
        var images = new List<PhotoUpload>();
        foreach (var file in request.Frames.Take(61))
        {
            images.Add(await UploadReader.ReadPhotoAsync(file));
        }

        var person = await _enrollmentService.EnrollFromCapturedAsync(CallerId, propertyId, request, images);
        return StatusCode(201, person);
    }

    // POST /api/v1/people/check-photo?propertyId=...      multipart: image
    // Is this picture good enough to enrol with? The app can call it for each tile as the photo is taken.
    [HttpPost("check-photo")]
    public async Task<IActionResult> CheckPhoto(Guid propertyId, IFormFile image)
    {
        var bytes = await UploadReader.ReadBytesAsync(image);
        var result = await _enrollmentService.CheckPhotoAsync(CallerId, propertyId, bytes);
        return Ok(result);
    }

    // GET /api/v1/people/list?propertyId=...[&category=Resident|Visitor|Guard|Other]
    [HttpGet("list")]
    public async Task<IActionResult> List(Guid propertyId, string? category)
    {
        var people = await _personService.ListAsync(CallerId, propertyId, category);
        return Ok(people);
    }

    // GET /api/v1/people/get?propertyId=...&personId=...
    [HttpGet("get")]
    public async Task<IActionResult> Get(Guid propertyId, Guid personId)
    {
        var person = await _personService.GetAsync(CallerId, propertyId, personId);
        return Ok(person);
    }

    // GET /api/v1/people/get-photo?propertyId=...&personId=...&angle=Front|Left|Right      the picture itself
    [HttpGet("get-photo")]
    public async Task<IActionResult> GetPhoto(Guid propertyId, Guid personId, string angle)
    {
        var photo = await _personService.GetPhotoAsync(CallerId, propertyId, personId, angle);
        return File(photo.Bytes, photo.ContentType);
    }

    // PUT /api/v1/people/update?propertyId=...&personId=...      JSON: name, phone, category, validUntil, note
    [HttpPut("update")]
    public async Task<IActionResult> Update(Guid propertyId, Guid personId, UpdatePersonRequest request)
    {
        var person = await _personService.UpdateAsync(CallerId, propertyId, personId, request);
        return Ok(person);
    }

    // POST /api/v1/people/disable-access?propertyId=...&personId=...      the person stays, but is no longer authorized
    [HttpPost("disable-access")]
    public async Task<IActionResult> DisableAccess(Guid propertyId, Guid personId)
    {
        var person = await _personService.SetAccessAsync(CallerId, propertyId, personId, true);
        return Ok(person);
    }

    // POST /api/v1/people/enable-access?propertyId=...&personId=...
    [HttpPost("enable-access")]
    public async Task<IActionResult> EnableAccess(Guid propertyId, Guid personId)
    {
        var person = await _personService.SetAccessAsync(CallerId, propertyId, personId, false);
        return Ok(person);
    }

    // DELETE /api/v1/people/delete?propertyId=...&personId=...      removes the person, the photos and the face numbers for good
    [HttpDelete("delete")]
    public async Task<IActionResult> Delete(Guid propertyId, Guid personId)
    {
        await _personService.DeleteAsync(CallerId, propertyId, personId);
        return NoContent();
    }

    // POST /api/v1/people/identify?propertyId=...      multipart: image
    // Who is in this picture? Every face with its best match among the enrolled people.
    [HttpPost("identify")]
    public async Task<IActionResult> Identify(Guid propertyId, IFormFile image)
    {
        var bytes = await UploadReader.ReadBytesAsync(image);
        var result = await _recognitionService.IdentifyAsync(CallerId, propertyId, bytes);
        return Ok(result);
    }
}
