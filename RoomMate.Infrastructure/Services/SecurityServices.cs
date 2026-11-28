using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Settings;

namespace RoomMate.Infrastructure.Services;

/// <summary>NFR-05: băm mật khẩu bằng PasswordHasher của ASP.NET Core Identity (PBKDF2, có salt).</summary>
public sealed class PasswordHashService : IPasswordHashService
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object Owner = new();

    public string Hash(string password) => Hasher.HashPassword(Owner, password);

    public bool Verify(string hash, string password) =>
        Hasher.VerifyHashedPassword(Owner, hash, password) != PasswordVerificationResult.Failed;
}

/// <summary>BR-06: access token JWT 15 phút, refresh token ngẫu nhiên 30 ngày (chỉ lưu bản băm SHA-256).</summary>
public sealed class TokenService(IOptions<JwtSettings> options) : ITokenService
{
    private readonly JwtSettings _jwt = options.Value;

    public IssuedTokens Issue(User user, DateTime now)
    {
        var accessExpires = now.AddMinutes(_jwt.AccessTokenExpiryMinutes);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(_jwt.Issuer, _jwt.Audience, claims, notBefore: now, expires: accessExpires, signingCredentials: credentials);
        var accessToken = new JwtSecurityTokenHandler().WriteToken(jwt);

        var refreshToken = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
        return new IssuedTokens(accessToken, accessExpires, refreshToken, HashRefreshToken(refreshToken), now.AddDays(_jwt.RefreshTokenExpiryDays));
    }

    public string HashRefreshToken(string refreshToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
}
