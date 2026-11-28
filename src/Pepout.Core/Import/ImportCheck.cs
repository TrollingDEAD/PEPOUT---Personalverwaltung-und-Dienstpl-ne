using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Core.Import;

/// <summary>Ergebnis der Plausibilitätsprüfung eines Imports.</summary>
public record ImportReport(IReadOnlyList<string> NewPeople, IReadOnlyList<string> Duplicates, IReadOnlyList<string> OddTimes, int Entries)
{
    public bool HasFindings => NewPeople.Count > 0 || Duplicates.Count > 0 || OddTimes.Count > 0;

    /// <summary>Kurzer Text für den Bestätigungsdialog.</summary>
    public string ToText(int maxPerGroup = 6)
    {
        var parts = new List<string>();
        void Group(string head, IReadOnlyList<string> items)
        {
            if (items.Count == 0) return;
            parts.Add(head + "\n  " + string.Join("\n  ", items.Take(maxPerGroup)) + (items.Count > maxPerGroup ? $"\n  … und {items.Count - maxPerGroup} weitere" : ""));
        }
        Group("Neue Personen (bisher nicht in dieser Filiale):", NewPeople);
        Group("Doppelte Namen im Plan:", Duplicates);
        Group("Auffällige Zeiten (unter 1 h oder über 12 h):", OddTimes);
        return string.Join("\n\n", parts);
    }
}

/// <summary>Prüft eingelesene Pläne vor der Übernahme: unbekannte Namen, doppelte Einträge, seltsame Zeiten.</summary>
public static class ImportCheck
{
    public static ImportReport Analyze(IEnumerable<ImportedPlan> plans, IEnumerable<(string First, string Last)> existing)
    {
        var known = existing.Select(e => Key(e.First, e.Last)).ToHashSet();
        var newPeople = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var odd = new List<string>();
        var entries = 0;

        foreach (var plan in plans)
        {
            var seen = new HashSet<string>();
            foreach (var e in plan.Employees)
            {
                var name = $"{e.LastName}, {e.FirstName}".Trim(' ', ',');
                if (!seen.Add(Key(e.FirstName, e.LastName))) duplicates.Add($"{name} ({plan.Sheet})");
                // Beim allerersten Import wären sonst alle „neu“.
                if (known.Count > 0 && !known.Contains(Key(e.FirstName, e.LastName))) newPeople.Add(name);

                for (var d = 0; d < 7; d++)
                {
                    var entry = e.Days[d];
                    if (entry.Kind == AssignmentKind.Unplanned) continue;
                    entries++;
                    if (!entry.HasTimes) continue;
                    var hours = entry.Span.TotalHours;
                    if (hours < 1 || hours > 12) odd.Add($"{name}, {plan.Monday.AddDays(d):dd.MM.yyyy}: {entry.Start:HH:mm}–{entry.End:HH:mm}");
                }
            }
        }
        return new ImportReport([.. newPeople], [.. duplicates], odd, entries);
    }

    private static string Key(string first, string last) => $"{last.Trim().ToLowerInvariant()}|{first.Trim().ToLowerInvariant()}";
}
