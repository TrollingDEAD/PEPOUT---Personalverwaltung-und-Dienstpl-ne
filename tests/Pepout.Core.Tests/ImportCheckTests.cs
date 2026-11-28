using Pepout.Core.Import;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class ImportCheckTests
{
    private static ImportedEmployee Emp(string first, string last, ShiftEntry? monday = null)
    {
        var e = new ImportedEmployee { FirstName = first, LastName = last, Department = "A" };
        if (monday is { } m) e.Days[0] = m;
        return e;
    }

    private static ImportedPlan Plan(params ImportedEmployee[] employees)
    {
        var p = new ImportedPlan { Sheet = "KW 01", Monday = new DateOnly(2026, 1, 5) };
        p.Employees.AddRange(employees);
        return p;
    }

    [Fact]
    public void Reports_new_people_duplicates_and_odd_times()
    {
        var work = new ShiftEntry(AssignmentKind.Work, new TimeOnly(8, 0), new TimeOnly(23, 0), 0);   // 15 h
        var plan = Plan(Emp("Anna", "Probe"), Emp("Anna", "Probe"), Emp("Ben", "Muster", work));

        var report = ImportCheck.Analyze([plan], [("Anna", "Probe")]);

        Assert.Equal(["Muster, Ben"], report.NewPeople);
        Assert.Single(report.Duplicates);
        Assert.Single(report.OddTimes);
        Assert.Contains("Muster", report.ToText());
    }

    [Fact]
    public void First_import_does_not_flag_everybody_as_new_and_normal_shift_is_fine()
    {
        var work = new ShiftEntry(AssignmentKind.Work, new TimeOnly(9, 0), new TimeOnly(17, 0), 30);
        var report = ImportCheck.Analyze([Plan(Emp("Ben", "Muster", work))], []);

        Assert.False(report.HasFindings);
        Assert.Equal(1, report.Entries);
    }
}
