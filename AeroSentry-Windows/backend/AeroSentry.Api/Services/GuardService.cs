using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Hubs;
using AeroSentry.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Every method takes adminId (the caller's id from the token) and only touches guards whose OwnerAdminId equals it.
// One admin can never see or change another admin's guards.
public class GuardService
{
    private readonly AppDbContext _db;
    private readonly ConnectionTracker _connections;
    private readonly PasswordHasher<User> _hasher = new PasswordHasher<User>();

    public GuardService(AppDbContext db, ConnectionTracker connections)
    {
        _db = db;
        _connections = connections;
    }

    public async Task<GuardResponse> CreateAsync(Guid adminId, RegisterRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        if (await _db.Users.AnyAsync(u => u.Email == email))
        {
            throw new ApiException(409, "Email already registered");
        }

        var guard = new User
        {
            Id = Guid.NewGuid(),
            FullName = request.FullName.Trim(),
            Email = email,
            PhoneNumber = request.PhoneNumber,
            Role = "Guard",
            OwnerAdminId = adminId
        };
        guard.PasswordHash = _hasher.HashPassword(guard, request.Password);

        _db.Users.Add(guard);
        await _db.SaveChangesAsync();

        return CopyToResponse(guard);
    }

    // status: nothing = everyone, "Active" or "Suspended" = only those.
    public async Task<List<GuardResponse>> ListAsync(Guid adminId, string? status)
    {
        var query = _db.Users.Where(u => u.Role == "Guard" && u.OwnerAdminId == adminId);

        if (status != null)
        {
            var wantsActive = status.Equals("Active", StringComparison.OrdinalIgnoreCase);
            var wantsSuspended = status.Equals("Suspended", StringComparison.OrdinalIgnoreCase);
            if (!wantsActive && !wantsSuspended)
            {
                throw new ApiException(400, "status must be Active or Suspended");
            }

            query = query.Where(u => u.IsActive == wantsActive);
        }

        var guards = await query.OrderBy(u => u.FullName).ToListAsync();

        var responses = new List<GuardResponse>();
        foreach (var item in guards)
        {
            responses.Add(CopyToResponse(item));
        }

        return responses;
    }

    public async Task<GuardResponse> SetStatusAsync(Guid adminId, Guid guardId, string status)
    {
        var guard = await FindGuardAsync(adminId, guardId);

        guard.IsActive = status == "Active";
        await _db.SaveChangesAsync();

        // A suspended guard must stop receiving live alerts NOW, not at their next reconnect.
        if (!guard.IsActive)
        {
            _connections.Disconnect(guard.Id);
        }

        return CopyToResponse(guard);
    }

    public async Task DeleteAsync(Guid adminId, Guid guardId)
    {
        var guard = await FindGuardAsync(adminId, guardId);

        // The alert history must always show who did what, so a guard who has handled alerts stays in the database.
        if (await _db.AlertActions.AnyAsync(a => a.ByUserId == guardId))
        {
            throw new ApiException(409, "This guard has handled alerts, so the account can not be deleted. Suspend the guard instead");
        }

        _db.Users.Remove(guard);   // the guard's property assignments are removed with it (cascade)
        await _db.SaveChangesAsync();

        _connections.Disconnect(guardId);
    }

    private async Task<User> FindGuardAsync(Guid adminId, Guid guardId)
    {
        var guard = await _db.Users.FirstOrDefaultAsync(
            u => u.Id == guardId && u.Role == "Guard" && u.OwnerAdminId == adminId);
        if (guard == null)
        {
            throw new ApiException(404, "Guard not found");
        }

        return guard;
    }

    // public: PropertyService uses it too.
    public GuardResponse CopyToResponse(User user)
    {
        GuardResponse response = new GuardResponse();
        response.Id = user.Id;
        response.FullName = user.FullName;
        response.Email = user.Email;
        response.Role = user.Role;
        response.Status = "Suspended";
        if (user.IsActive)
        {
            response.Status = "Active";
        }
        return response;
    }
}
