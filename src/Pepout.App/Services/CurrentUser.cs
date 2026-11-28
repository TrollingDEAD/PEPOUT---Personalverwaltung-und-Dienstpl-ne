using Pepout.Core.Models;

namespace Pepout.App.Services;

/// <summary>
/// Angemeldeter Benutzer. Solange es keine Konten gibt, arbeitet jeder als „Lokal“ mit Leitungsrechten.
/// Rechte: Lesen (nur ansehen), Planen (bearbeiten), Leitung (zusätzlich Einstellungen, Regeln, Benutzer, Gesundheitsdaten).
/// </summary>
public static class CurrentUser
{
    public static string Name { get; private set; } = Environment.UserName;
    public static UserRole Role { get; private set; } = UserRole.Manager;
    public static bool AuthEnabled { get; private set; }

    public static bool CanEdit => Role >= UserRole.Planner;
    public static bool IsManager => Role == UserRole.Manager;
    /// <summary>Krankheitsdaten sehen nur Leitung und Planer.</summary>
    public static bool CanSeeSensitive => Role >= UserRole.Planner;

    public static event Action? Changed;

    public static void SignIn(AppUser user)
    {
        Name = user.Name;
        Role = user.Role;
        AuthEnabled = true;
        Changed?.Invoke();
    }

    public static void SignOut()
    {
        Name = Environment.UserName;
        Role = UserRole.Manager;
        AuthEnabled = false;
        Changed?.Invoke();
    }

    public const string ReadOnlyMessage = "Nur Lesezugriff – mit deiner Rolle kannst du hier nichts ändern.";

    /// <summary>Seiten, die eine Rolle nicht sieht (Löhne, Krankheitsdaten, Einstellungen, Protokoll).</summary>
    public static bool CanOpen(string key) => Role switch
    {
        UserRole.Manager => true,
        UserRole.Planner => key is not ("settings" or "rules" or "pay" or "employees" or "audit"),
        _ => key is not ("settings" or "rules" or "pay" or "employees" or "audit" or "sick" or "evaluation" or "scenario" or "swaps"),
    };

    public static string RoleText(UserRole role) => role switch { UserRole.Viewer => "Lesen", UserRole.Planner => "Planen", _ => "Leitung" };
}
