using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App.ViewModels;

public static class Palette
{
    private static SolidColorBrush B(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // Theme-Ressourcen (WPF-UI) – so passt das Raster in Dunkel und Hell.
    public const string KeyGrid = "ControlStrokeColorDefaultBrush";
    public const string KeyHeader = "ControlFillColorSecondaryBrush";
    public const string KeySection = "ControlFillColorTertiaryBrush";
    public const string KeyCell = "CardBackgroundFillColorDefaultBrush";

    public static readonly Brush Violation = B("#F0605A");

    // Halbtransparente Töne: lesbar auf dunklem und hellem Hintergrund.
    public static readonly Brush Early = B("#66F2B134"), Late = B("#6642A5F5"), Free = B("#33909090"),
        Vacation = B("#6643A047"), Sick = B("#66E53935"), School = B("#669C27B0"),
        Seminar = B("#6600ACC1"), Through = B("#66FF9800");

    public static Brush For(ShiftEntry e) => e.Kind switch
    {
        AssignmentKind.Work when e.Start is { } s && s < new TimeOnly(11, 0) => Early,
        AssignmentKind.Work => Late,
        AssignmentKind.Free => Free,
        AssignmentKind.Vacation => Vacation,
        AssignmentKind.Sick => Sick,
        AssignmentKind.School => School,
        AssignmentKind.Seminar => Seminar,
        AssignmentKind.Through => Through,
        _ => Brushes.Transparent,
    };
}

/// <summary>Eine Tageszelle im Wochenraster (Mitarbeiter × Tag).</summary>
public partial class DayCell(PlanViewModel plan, PlanRow row, DateOnly date) : ObservableObject
{
    private ShiftEntry _entry = ShiftEntry.Unplanned;

    public PlanRow Row { get; } = row;
    public DateOnly Date { get; } = date;

    public string Text
    {
        get => ShiftParser.Format(_entry);
        set => plan.TryEdit(this, value);
    }

    public Brush Background => Palette.For(_entry);
    public string PauseText => _entry.HasTimes ? _entry.BreakMinutes.ToString() : "";
    public string HoursText => _entry.HasTimes ? _entry.NetHours.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) : "";
    /// <summary>Text für den Aushang (Druck).</summary>
    public string PostingText => ShiftParser.FormatPosting(_entry);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Border))] private string? _violation;
    public Brush Border => Violation is null ? Brushes.Transparent : Palette.Violation;

    public void SetEntry(ShiftEntry e)
    {
        _entry = e;
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Background));
        OnPropertyChanged(nameof(PauseText));
        OnPropertyChanged(nameof(HoursText));
        OnPropertyChanged(nameof(PostingText));
    }

    /// <summary>Zeigt nach einer Eingabe den normalisierten Wert (oder den alten bei ungültiger Eingabe).</summary>
    public void RefreshText() =>
        Application.Current.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(Text)));
}

public partial class PlanRow(PlanViewModel plan, Employee? employee, string title) : ObservableObject
{
    private string _note = "";

    public Employee? Employee { get; } = employee;
    public bool IsHeader => Employee is null;
    public string Title { get; } = title;
    public DayCell[] Cells { get; set; } = [];
    public string SollText => Employee is not { WeeklyHours: > 0 } e ? "" : e.WeeklyHours.ToString("0.#");

    [ObservableProperty] private string _weekHoursText = "";
    [ObservableProperty] private string _deltaText = "";

    public string Note
    {
        get => _note;
        set
        {
            if (_note == value) return;
            _note = value ?? "";
            OnPropertyChanged();
            plan.NoteChanged(this);
        }
    }

    public void LoadNote(string text) => _note = text;
}

public partial class CoverageCell : ObservableObject
{
    [ObservableProperty] private int _early;
    [ObservableProperty] private int _late;
    [ObservableProperty] private int _vacation;
}
