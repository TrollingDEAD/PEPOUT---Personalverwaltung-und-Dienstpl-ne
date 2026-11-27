namespace Pepout.App.Services;

/// <summary>Startparameter: <c>--page=day</c> öffnet direkt eine Seite, <c>--date=2026-11-27</c> setzt Tag bzw. Woche.</summary>
public record StartOptions(string? Page, DateOnly? Date)
{
    public static StartOptions Parse(IEnumerable<string> args)
    {
        string? page = null;
        DateOnly? date = null;
        foreach (var a in args)
        {
            if (a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase)) page = a[7..].Trim().ToLowerInvariant();
            else if (a.StartsWith("--date=", StringComparison.OrdinalIgnoreCase) && DateOnly.TryParse(a[7..], out var d)) date = d;
        }
        return new StartOptions(page, date);
    }
}
