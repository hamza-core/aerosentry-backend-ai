using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// The saved authorized people of a property: list, look at, change, switch off, remove.
// Only the admin who owns the property can do any of this.
public class PersonService
{
    private readonly AppDbContext _db;
    private readonly AccessService _access;

    public PersonService(AppDbContext db, AccessService access)
    {
        _db = db;
        _access = access;
    }

    public async Task<List<PersonResponse>> ListAsync(Guid adminId, Guid propertyId, string? category)
    {
        if (category != null && !PersonCategory.All.Contains(category))
        {
            throw new ApiException(400, $"category must be one of: {string.Join(", ", PersonCategory.All)}");
        }
        await CheckOwnsAsync(adminId, propertyId);

        var query = _db.AuthorizedPeople.Where(p => p.PropertyId == propertyId);
        if (category != null)
        {
            query = query.Where(p => p.Category == category);
        }

        var people = await query.OrderBy(p => p.Category).ThenBy(p => p.Name).ToListAsync();
        var responses = new List<PersonResponse>();
        foreach (var person in people)
        {
            var response = CopyToResponse(person);
            await SetPhotoAnglesAsync(response);
            responses.Add(response);
        }

        return responses;
    }

    public async Task<PersonResponse> GetAsync(Guid adminId, Guid propertyId, Guid personId)
    {
        var person = await FindPersonAsync(adminId, propertyId, personId);
        return await CopyToFullResponseAsync(person);
    }

    public async Task<PersonResponse> UpdateAsync(Guid adminId, Guid propertyId, Guid personId, UpdatePersonRequest request)
    {
        var person = await FindPersonAsync(adminId, propertyId, personId);

        person.Name = request.Name.Trim();
        person.Phone = EmptyToNull(request.Phone);
        person.Category = request.Category;
        person.ValidUntil = request.ValidUntil;
        person.Note = EmptyToNull(request.Note);
        await _db.SaveChangesAsync();

        return await CopyToFullResponseAsync(person);
    }

    // disabled = true: the person stays saved but is not authorized any more.
    public async Task<PersonResponse> SetAccessAsync(Guid adminId, Guid propertyId, Guid personId, bool disabled)
    {
        var person = await FindPersonAsync(adminId, propertyId, personId);

        person.AccessDisabled = disabled;
        await _db.SaveChangesAsync();

        return await CopyToFullResponseAsync(person);
    }

    public async Task DeleteAsync(Guid adminId, Guid propertyId, Guid personId)
    {
        var person = await FindPersonAsync(adminId, propertyId, personId);

        // Old alerts keep the person's name as text, but must not point at a person who is gone.
        var oldAlerts = await _db.Alerts.Where(a => a.RecognizedPersonId == personId).ToListAsync();
        foreach (var alert in oldAlerts)
        {
            alert.RecognizedPersonId = null;
        }

        // The photos and the face numbers are removed with the person (cascade): face data is deleted for good.
        _db.AuthorizedPeople.Remove(person);
        await _db.SaveChangesAsync();
    }

    public async Task<PhotoUpload> GetPhotoAsync(Guid adminId, Guid propertyId, Guid personId, string angle)
    {
        if (!PersonAngle.Any.Contains(angle) && !PersonAngle.IsFrame(angle))
        {
            throw new ApiException(400, $"angle must be one of: {string.Join(", ", PersonAngle.Any)}");
        }
        await CheckOwnsAsync(adminId, propertyId);

        var photo = await _db.PersonPhotos.FirstOrDefaultAsync(
            ph => ph.PersonId == personId && ph.Angle == angle && ph.Person.PropertyId == propertyId);
        if (photo == null)
        {
            throw new ApiException(404, "Photo not found");
        }

        return new PhotoUpload { Bytes = photo.Image, ContentType = photo.ContentType };
    }

    // ---- shared with the two other face services ----

    // "Authorized", "Disabled" or "Expired". Worked out each time, never stored.
    public string StatusOf(AuthorizedPerson person)
    {
        if (person.AccessDisabled)
        {
            return PersonStatus.Disabled;
        }
        if (person.ValidUntil != null && person.ValidUntil < DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return PersonStatus.Expired;
        }
        return PersonStatus.Authorized;
    }

    public PersonResponse CopyToResponse(AuthorizedPerson person)
    {
        PersonResponse response = new PersonResponse();
        response.Id = person.Id;
        response.PropertyId = person.PropertyId;
        response.Name = person.Name;
        response.Phone = person.Phone;
        response.Category = person.Category;
        response.ValidUntil = person.ValidUntil;
        response.Note = person.Note;
        response.Status = StatusOf(person);
        response.AccessDisabled = person.AccessDisabled;
        response.EnrolledAtUtc = person.EnrolledAtUtc;
        response.PhotoAngles = PersonAngle.All.ToList();   // see SetPhotoAnglesAsync
        return response;
    }

    // "   " and "" are saved as null.
    public string? EmptyToNull(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        return text.Trim();
    }

    // ---- helpers ----

    private async Task CheckOwnsAsync(Guid adminId, Guid propertyId)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
    }

    // The pictures are not loaded here (they are big).
    private async Task<AuthorizedPerson> FindPersonAsync(Guid adminId, Guid propertyId, Guid personId)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var person = await _db.AuthorizedPeople.FirstOrDefaultAsync(p => p.Id == personId && p.PropertyId == propertyId);
        if (person == null)
        {
            throw new ApiException(404, "Person not found");
        }

        return person;
    }

    private async Task<PersonResponse> CopyToFullResponseAsync(AuthorizedPerson person)
    {
        var response = CopyToResponse(person);
        await SetPhotoAnglesAsync(response);
        return response;
    }

    // A person enrolled from 30 frames has Frame01 ... Frame30 instead of Front / Left / Right: name what is really
    // stored. Only the names are read, never the pictures.
    private async Task SetPhotoAnglesAsync(PersonResponse person)
    {
        var frameNames = await _db.PersonPhotos
            .Where(ph => ph.PersonId == person.Id && ph.Angle.StartsWith("Frame"))
            .Select(ph => ph.Angle)
            .ToListAsync();

        if (frameNames.Count > 0)
        {
            frameNames.Sort(StringComparer.Ordinal);
            person.PhotoAngles = frameNames;
        }
    }
}
