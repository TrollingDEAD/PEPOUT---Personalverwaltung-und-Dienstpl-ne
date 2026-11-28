using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;

namespace Pepout.Data;

/// <summary>Lokale Anmeldung: Konten mit Rolle, Passwörter nur als gesalzener PBKDF2-Hash.</summary>
public class AuthService(IDbContextFactory<PepoutDbContext> factory)
{
    private const int Iterations = 120_000;

    public static string Hash(string password, string salt) =>
        Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), Iterations, HashAlgorithmName.SHA256, 32));

    public static string NewSalt() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    public async Task<bool> AnyActiveAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Users.AnyAsync(u => u.IsActive);
    }

    public async Task<AppUser?> AuthenticateAsync(string name, string password)
    {
        await using var db = await factory.CreateDbContextAsync();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.IsActive && u.Name == name.Trim());
        if (user is null) return null;
        var hash = Convert.FromBase64String(Hash(password, user.Salt));
        return CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(user.PasswordHash)) ? user : null;
    }

    public async Task<AppUser> CreateAsync(string name, string password, UserRole role)
    {
        await using var db = await factory.CreateDbContextAsync();
        var salt = NewSalt();
        var user = new AppUser { Name = name.Trim(), Salt = salt, PasswordHash = Hash(password, salt), Role = role };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async Task SetPasswordAsync(int id, string password)
    {
        await using var db = await factory.CreateDbContextAsync();
        var u = await db.Users.FirstAsync(x => x.Id == id);
        u.Salt = NewSalt();
        u.PasswordHash = Hash(password, u.Salt);
        await db.SaveChangesAsync();
    }

    /// <summary>Es muss immer mindestens eine aktive Leitung übrig bleiben, sonst sperrt man sich aus.</summary>
    public async Task<bool> WouldLockOutAsync(int userId, bool deactivate, UserRole? newRole)
    {
        await using var db = await factory.CreateDbContextAsync();
        var others = await db.Users.CountAsync(u => u.Id != userId && u.IsActive && u.Role == UserRole.Manager);
        var me = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
        var staysManager = !deactivate && (newRole ?? me.Role) == UserRole.Manager;
        return others == 0 && !staysManager && me.Role == UserRole.Manager;
    }
}
