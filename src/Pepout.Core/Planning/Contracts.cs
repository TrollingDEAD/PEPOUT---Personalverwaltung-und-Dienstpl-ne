using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public record EffectiveContract(double WeeklyHours, int VacationDays, double HourlyRate);

public static class ContractRules
{
    /// <summary>Vertragswerte zum Stichtag: der jüngste Vertragseintrag, der schon gilt, sonst die Stammdaten der Person.</summary>
    public static EffectiveContract At(Employee e, IEnumerable<EmployeeContract> contracts, DateOnly date)
    {
        var c = contracts.Where(x => x.EmployeeId == e.Id && x.ValidFrom <= date).OrderByDescending(x => x.ValidFrom).FirstOrDefault();
        return c is null
            ? new EffectiveContract(e.WeeklyHours, e.VacationDays, e.HourlyRate)
            : new EffectiveContract(c.WeeklyHours, c.VacationDays, c.HourlyRate > 0 ? c.HourlyRate : e.HourlyRate);
    }

    /// <summary>Setzt Soll-Stunden, Urlaubsanspruch und Stundenlohn der geladenen (losgelösten) Personen auf den Stand eines Stichtags.</summary>
    public static void Apply(IEnumerable<Employee> employees, IReadOnlyList<EmployeeContract> contracts, DateOnly date)
    {
        if (contracts.Count == 0) return;
        foreach (var e in employees)
        {
            var c = At(e, contracts, date);
            e.WeeklyHours = c.WeeklyHours;
            e.VacationDays = c.VacationDays;
            e.HourlyRate = c.HourlyRate;
        }
    }

    /// <summary>Hinweise zu Probezeit und Befristung innerhalb der nächsten Tage.</summary>
    public static IReadOnlyList<(Employee Employee, string Text, DateOnly Date)> Milestones(IEnumerable<Employee> employees, DateOnly today, int days = 45)
    {
        var list = new List<(Employee, string, DateOnly)>();
        foreach (var e in employees)
        {
            if (e.ProbationEnd is { } p && p >= today && p <= today.AddDays(days)) list.Add((e, $"Probezeit endet am {p:dd.MM.yyyy}", p));
            if (e.ContractEnd is { } c && c >= today && c <= today.AddDays(days)) list.Add((e, $"Befristung endet am {c:dd.MM.yyyy}", c));
        }
        return [.. list.OrderBy(x => x.Item3)];
    }
}
