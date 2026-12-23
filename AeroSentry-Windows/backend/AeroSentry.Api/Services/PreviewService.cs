using AeroSentry.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// The live detection preview: who may watch it, and the newest picture of a wall.
public class PreviewService
{
    private readonly PreviewStore _store;
    private readonly AppDbContext _db;
    private readonly AccessService _access;

    public PreviewService(PreviewStore store, AppDbContext db, AccessService access)
    {
        _store = store;
        _db = db;
        _access = access;
    }

    public bool Publish(Guid wallId, byte[] jpeg)
    {
        return _store.Put(wallId, jpeg);
    }

    public PreviewFrame? Latest(Guid wallId)
    {
        return _store.Get(wallId);
    }

    public async Task<bool> CanViewAsync(Guid userId, string role, Guid propertyId, Guid wallId)
    {
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            return false;
        }

        return await _db.Walls.AnyAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId);
    }
}
