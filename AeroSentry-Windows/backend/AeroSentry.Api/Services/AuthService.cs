using System.Security.Claims;
using System.Text;
using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AeroSentry.Api.Services;

// Register, log in, and "who am I".
public class AuthService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    // Turns a password into a hash that cannot be turned back, and checks a password against a hash.
    private readonly PasswordHasher<User> _hasher = new PasswordHasher<User>();

    public AuthService(AppDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    // Anyone who registers becomes an Admin (guards are created by an admin, see GuardService).
    public async Task<UserResponse> RegisterAsync(RegisterRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        if (await _db.Users.AnyAsync(u => u.Email == email))
        {
            throw new ApiException(409, "Email already registered");
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            FullName = request.FullName.Trim(),
            Email = email,
            Role = "Admin"
        };
        user.PasswordHash = _hasher.HashPassword(user, request.Password);   // the password itself is never saved

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        return CopyToResponse(user);
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);

        // The same message for "no such email" and "wrong password", so nobody can find out which emails exist.
        if (user == null ||
            _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            throw new ApiException(401, "Invalid email or password");
        }

        if (!user.IsActive)
        {
            throw new ApiException(403, "Account suspended");
        }

        var expires = DateTime.UtcNow.AddMinutes(int.Parse(_config["Jwt:ExpiryMinutes"]!));

        return new LoginResponse
        {
            AccessToken = CreateToken(user, expires),
            ExpiresAtUtc = expires,
            User = CopyToResponse(user)
        };
    }

    public async Task<UserResponse?> GetUserAsync(Guid id)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
        {
            return null;
        }

        return CopyToResponse(user);
    }

    // The login token (JWT): it says who the user is and their role, and is SIGNED with our key, so nobody can change it.
    private string CreateToken(User user, DateTime expires)
    {
        var claims = new Claim[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim("role", user.Role)
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _config["Jwt:Issuer"],
            Audience = _config["Jwt:Audience"],
            Expires = expires,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private UserResponse CopyToResponse(User user)
    {
        UserResponse response = new UserResponse();
        response.Id = user.Id;
        response.FullName = user.FullName;
        response.Email = user.Email;
        response.PhoneNumber = user.PhoneNumber;
        response.Role = user.Role;
        return response;
    }
}
