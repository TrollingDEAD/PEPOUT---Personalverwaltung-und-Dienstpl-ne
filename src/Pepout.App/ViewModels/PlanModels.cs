using System.Collections.ObjectModel;
using System.Globalization;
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
    public static readonly Brush Ok = B("#4CB86A"), Warn = B("#E3A33B"), Error = B("#F0605A");

    // Halbtransparente Töne: lesbar auf dunklem und hellem Hintergrund.
    public static readonly Brush Early = B("#66F2B134"), Mid = B("#66B0BEC5"), Late = B("#6642A5F5"), Free = B("#33909090"),
        Vacation = B("#6643A047"), Sick = B("#66E53935"), School = B("#669C27B0"),
        Seminar = B("#6600ACC1"), Through = B("#66FF9800");

    /// <summary>Gedeckte Abteilungsfarben für Akzentbalken und Initialen.</summary>
    private static readonly Color[] DeptColors =
    [
        Color.FromRgb(0x5B, 0x9B, 0xD5), Color.FromRgb(0x70, 0xAD, 0x6B), Color.FromRgb(0xE0, 0x9F, 0x3E), Color.FromRgb(0xB0, 0x7A, 0xC9),
        Color.FromRgb(0xD9, 0x6C, 0x6C), Color.FromRgb(0x4F, 0xB3, 0xA9), Color.FromRgb(0xC9, 0x8B, 0x5E), Color.FromRgb(0x8A, 0x9B, 0xAE),
    ];

    public static Color DeptColor(int index) => DeptColors[Math.Abs(index) % DeptColors.Length];

    public static Brush DeptBrush(int index)
    {
        var b = new SolidColorBrush(DeptColor(index));
        b.Freeze();
        return b;
    }

    /// <summary>Akzentfarbe des Themes mit Transparenz, z. B. für die Hervorhebung des heutigen Tages.</summary>
    public static Brush AccentTint(double alpha)
    {
        var c = Application.Current?.TryFindResource("SystemAccentColorPrimary") is Color found ? found : Color.FromRgb(0x4C, 0x8D, 0xFF);
        var b = new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static readonly Brush WeekendTint = B("#14808080"), Zebra = B("#0C808080");

    public static Brush For(ShiftEntry e, BranchConfig config) => e.Kind switch
    {
        AssignmentKind.Work => ShiftClassifier.Classify(e, config) switch
        {
            ShiftClass.Early => Early,
            ShiftClass.Late => Late,
            _ => Mid,
        },
        AssignmentKind.Free => Free,
        AssignmentKind.Vacation => Vacation,
        AssignmentKind.Sick => Sick,
        AssignmentKind.School => School,
        AssignmentKind.Seminar => Seminar,
        AssignmentKind.Through => Through,
        _ => Brushes.Transparent,
    };

    public static Brush For(CheckSeverity s) => s switch { CheckSeverity.Ok => Ok, CheckSeverity.Warning => Warn, _ => Error };
}

/// <summary>Eine Tageszelle im Wochenraster (Mitarbeiter × Tag).</summary>
public partial class DayCell(PlanViewModel plan, PlanRow row, DateOnly date) : ObservableObject
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private ShiftEntry _entry = ShiftEntry.Unplanned;

    public PlanRow Row { get; } = row;
    public DateOnly Date { get; } = date;

    public string Text
    {
        get => ShiftParser.Format(_entry);
        set => plan.TryEdit(this, value);
    }

    public Brush Background => Palette.For(_entry, plan.Config);
    public string PauseText => _entry.HasTimes ? _entry.BreakMinutes.ToString() : "";
    public string HoursText => _entry.HasTimes ? _entry.NetHours.ToString("0.0", De) : "";
    /// <summary>Text für den Aushang (Druck).</summary>
    public string PostingText => ShiftParser.FormatPosting(_entry);

    /// <summary>Tooltip: Pause und Nettozeit, darunter Prüfmeldungen zu dieser Zelle.</summary>
    public string? Tip
    {
        get
        {
            var parts = new List<string>();
            if (_entry.HasTimes) parts.Add($"Pause {_entry.BreakMinutes} Min · {_entry.NetHours.ToString("0.00", De)} Std netto");
            if (Violation is not null) parts.Add(Violation);
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Border)), NotifyPropertyChangedFor(nameof(Tip))] private string? _violation;
    public Brush Border => Violation is null ? Brushes.Transparent : Palette.Violation;

    public ShiftEntry Entry => _entry;

    /// <summary>Gegenüber dem zuletzt veröffentlichten Stand (Aushang) geändert.</summary>
    [ObservableProperty] private bool _changedSincePublish;

    public void SetEntry(ShiftEntry e)
    {
        _entry = e;
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Background));
        OnPropertyChanged(nameof(PauseText));
        OnPropertyChanged(nameof(HoursText));
        OnPropertyChanged(nameof(PostingText));
        OnPropertyChanged(nameof(Tip));
    }

    /// <summary>Zeigt nach einer Eingabe den normalisierten Wert (oder den alten bei ungültiger Eingabe).</summary>
    public void RefreshText() =>
        Application.Current.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(Text)));
}

public partial class PlanRow(PlanViewModel plan, Employee? employee, string title, string section, int sectionIndex) : ObservableObject
{
    private string _note = "";

    public Employee? Employee { get; } = employee;
    public bool IsHeader => Employee is null;
    public string Title { get; } = title;
    /// <summary>Abteilung, zu der die Zeile gehört (bei Kopfzeilen: der eigene Name).</summary>
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public DayCell[] Cells { get; set; } = [];
    public string Initial => string.IsNullOrWhiteSpace(Employee?.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
    public string SubText => Employee is null ? "" : Employee.WeeklyHours > 0 ? $"Soll {Employee.WeeklyHours:0.#} Std" : "Aushilfe auf Abruf";

    [ObservableProperty] private string _weekHoursText = "";
    [ObservableProperty] private string _deltaText = "";
    [ObservableProperty] private string _sumText = "";
    [ObservableProperty] private double _hoursValue;
    [ObservableProperty] private double _sollValue;
    [ObservableProperty] private Brush _hoursBrush = Palette.Ok;
    /// <summary>Für Abteilungs-Kopfzeilen: "4 Personen · 152 / 160 Std".</summary>
    [ObservableProperty] private string _summary = "";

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
    [ObservableProperty] private int _mid;
    [ObservableProperty] private int _late;
    [ObservableProperty] private int _vacation;
}

/// <summary>Ein Prüfpunkt im Wochen-Check mit seinen Fundstellen.</summary>
public partial class CheckViewModel(string key) : ObservableObject
{
    private static readonly Dictionary<string, string> Short = new()
    {
        ["staffing"] = "Besetzung", ["cash"] = "Kasse", ["close"] = "Abschluss", ["skills"] = "Fähigkeiten", ["breaks"] = "Pausen",
        ["law"] = "Arbeitszeit", ["vacation"] = "Urlaub", ["target"] = "Soll", ["empty"] = "Ohne Eintrag", ["wishes"] = "Wünsche",
        ["consecutive"] = "Am Stück", ["sequence"] = "Spät→Früh", ["expiry"] = "Ablauf", ["holiday"] = "Feiertag", ["trainee"] = "Azubi", ["person"] = "Personen",
    };

    public string Key { get; } = key;
    public string ShortTitle => Short.TryGetValue(Key, out var s) ? s : Title;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShortTitle))] private string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))] private int _count;
    [ObservableProperty] private Brush _indicator = Palette.Ok;
    [ObservableProperty] private bool _isExpanded;
    public bool HasIssues => Count > 0;
    public ObservableCollection<CheckItem> Items { get; } = [];

    public void Update(CheckResult r)
    {
        Title = r.Title;
        Count = r.Count;
        Indicator = Palette.For(r.Severity);
        Items.Clear();
        foreach (var i in r.Items) Items.Add(i);
        if (r.Items.Count == 0) IsExpanded = false;
    }
}

/// <summary>Ein Balken der Halbstunden-Besetzung in der Tageskopfzeile.</summary>
public record SlotBarInfo(double Height, Brush Fill, string Tip);
