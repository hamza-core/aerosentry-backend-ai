using AeroSentry.Api.Data;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// The one rule for "who may see a property", used by every feature that lives inside a property.
// "Not yours" and "does not exist" look the same to the caller (404), so ids cannot be guessed.
public class AccessService
{
    private readonly AppDbContext _db;

    public AccessService(AppDbContext db)
    {
        _db = db;
    }

    // Admin: properties I own. Guard: properties I am assigned to.
    public IQueryable<Property> VisibleProperties(Guid userId, string role)
    {
        if (role == "Admin")
        {
            return _db.Properties.Where(p => p.OwnerAdminId == userId);
        }

        return _db.Properties.Where(p => p.PropertyGuards.Any(pg => pg.GuardId == userId));
    }

    // May this person SEE the property? (admin who owns it, or assigned guard)
    public async Task<bool> CanSeePropertyAsync(Guid userId, string role, Guid propertyId)
    {
        return await VisibleProperties(userId, role).AnyAsync(p => p.Id == propertyId);
    }

    // May this admin CHANGE the property? (only the owner)
    public async Task<bool> OwnsPropertyAsync(Guid adminId, Guid propertyId)
    {
        return await _db.Properties.AnyAsync(p => p.Id == propertyId && p.OwnerAdminId == adminId);
    }
}
