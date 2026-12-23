using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Admins work with properties they own. Guards can only read properties they are assigned to.
public class PropertyService
{
    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly GuardService _guardService;

    public PropertyService(AppDbContext db, AccessService access, GuardService guardService)
    {
        _db = db;
        _access = access;
        _guardService = guardService;
    }

    public async Task<PropertyResponse> CreateAsync(Guid adminId, PropertyRequest request)
    {
        CheckCoordinates(request);

        var property = new Property { Id = Guid.NewGuid(), OwnerAdminId = adminId };
        CopyValues(property, request);

        _db.Properties.Add(property);
        await _db.SaveChangesAsync();

        return CopyToResponse(property, "Admin");
    }

    public async Task<List<PropertyResponse>> ListAsync(Guid userId, string role, string? search)
    {
        // A query, not data yet: nothing runs in the database until ToListAsync().
        var query = _access.VisibleProperties(userId, role);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();

            // A guard never sees the address, so a guard must not be able to search by it either:
            // otherwise they could find an address by guessing it letter by letter.
            if (role == "Admin")
            {
                query = query.Where(p => p.Name.ToLower().Contains(term) || p.Address.ToLower().Contains(term));
            }
            else
            {
                query = query.Where(p => p.Name.ToLower().Contains(term));
            }
        }

        var properties = await query.OrderBy(p => p.Name).ToListAsync();

        var responses = new List<PropertyResponse>();
        foreach (var item in properties)
        {
            responses.Add(CopyToResponse(item, role));
        }

        return responses;
    }

    public async Task<PropertyResponse> GetAsync(Guid userId, string role, Guid propertyId)
    {
        var property = await _access.VisibleProperties(userId, role).FirstOrDefaultAsync(p => p.Id == propertyId);
        if (property == null)
        {
            throw new ApiException(404, "Property not found");
        }

        return CopyToResponse(property, role);
    }

    public async Task<PropertyResponse> UpdateAsync(Guid adminId, Guid propertyId, PropertyRequest request)
    {
        CheckCoordinates(request);
        var property = await FindOwnedAsync(adminId, propertyId);

        CopyValues(property, request);
        await _db.SaveChangesAsync();

        return CopyToResponse(property, "Admin");
    }

    public async Task DeleteAsync(Guid adminId, Guid propertyId)
    {
        var property = await FindOwnedAsync(adminId, propertyId);

        // The incident history must stay: a property that has raised alerts can not be deleted.
        if (await _db.Alerts.AnyAsync(a => a.DetectionEvent.Wall.Camera.PropertyId == propertyId))
        {
            throw new ApiException(409, "This property has alerts, so it can not be deleted");
        }

        await _db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.DeleteOwnedProperty {property.Id}, {adminId}");
    }

    // ---- which guards work at a property (admin only) ----

    public async Task<List<GuardResponse>> ListGuardsAsync(Guid adminId, Guid propertyId)
    {
        await FindOwnedAsync(adminId, propertyId);

        var guards = await _db.PropertyGuards
            .Where(pg => pg.PropertyId == propertyId)
            .Select(pg => pg.Guard)
            .OrderBy(g => g.FullName)
            .ToListAsync();

        var responses = new List<GuardResponse>();
        foreach (var guard in guards)
        {
            responses.Add(_guardService.CopyToResponse(guard));
        }

        return responses;
    }

    // Assigning the same guard twice is harmless.
    public async Task AssignGuardAsync(Guid adminId, Guid propertyId, Guid guardId)
    {
        var ownsProperty = await _access.OwnsPropertyAsync(adminId, propertyId);
        var ownsGuard = await _db.Users.AnyAsync(
            u => u.Id == guardId && u.Role == "Guard" && u.OwnerAdminId == adminId);
        if (!ownsProperty || !ownsGuard)
        {
            throw new ApiException(404, "Property or guard not found");
        }

        var alreadyAssigned = await _db.PropertyGuards.AnyAsync(
            pg => pg.PropertyId == propertyId && pg.GuardId == guardId);
        if (!alreadyAssigned)
        {
            _db.PropertyGuards.Add(new PropertyGuard { PropertyId = propertyId, GuardId = guardId });
            await _db.SaveChangesAsync();
        }
    }

    // Removing an assignment that does not exist is harmless.
    public async Task UnassignGuardAsync(Guid adminId, Guid propertyId, Guid guardId)
    {
        await FindOwnedAsync(adminId, propertyId);

        var assignment = await _db.PropertyGuards.FirstOrDefaultAsync(
            pg => pg.PropertyId == propertyId && pg.GuardId == guardId);
        if (assignment != null)
        {
            _db.PropertyGuards.Remove(assignment);
            await _db.SaveChangesAsync();
        }
    }

    // ---- helpers ----

    private async Task<Property> FindOwnedAsync(Guid adminId, Guid propertyId)
    {
        var property = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.OwnerAdminId == adminId);
        if (property == null)
        {
            throw new ApiException(404, "Property not found");
        }

        return property;
    }

    // Latitude and longitude must come together or not at all.
    private void CheckCoordinates(PropertyRequest request)
    {
        if (request.Latitude.HasValue != request.Longitude.HasValue)
        {
            throw new ApiException(400, "Send both latitude and longitude, or neither");
        }
    }

    private void CopyValues(Property property, PropertyRequest request)
    {
        property.Name = request.Name.Trim();
        property.Address = request.Address.Trim();
        property.Latitude = request.Latitude;
        property.Longitude = request.Longitude;
        property.Note = null;
        if (request.Note != null)
        {
            property.Note = request.Note.Trim();
        }
    }

    // Guards never receive the address.
    private PropertyResponse CopyToResponse(Property property, string role)
    {
        PropertyResponse response = new PropertyResponse();
        response.Id = property.Id;
        response.Name = property.Name;
        if (role == "Admin")
        {
            response.Address = property.Address;
        }
        else
        {
            response.Address = null;   // a guard never receives the address
        }
        response.Latitude = property.Latitude;
        response.Longitude = property.Longitude;
        response.CreatedAtUtc = property.CreatedAtUtc;
        response.Note = property.Note;
        return response;
    }
}
