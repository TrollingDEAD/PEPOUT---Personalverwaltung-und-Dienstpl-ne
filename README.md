# PEPOUT – Personalverwaltung und Dienstplan

Windows-Desktop-App (C# / .NET 10 / WPF) zur Dienstplanerstellung und Personalverwaltung. Pläne sind für den Druck auf A3 quer ausgelegt.

## Funktionen

- **Planen:** Wochenplan mit Live-Prüfung, Tagesansicht, Einzelplan (4–12 Wochen oder Jahr, Druck/Bild), Standardwochen A/B und eigene Vorlagen, Wünsche, Rückgängig/Wiederholen, Dienste tauschen, **Automatisch füllen** (Standardwoche + Lücken)
- **Regeln:** 14 Prüfungen einstellbar, eigene Regeln (Fähigkeit/Besetzung im Zeitfenster), verbindliche Regeln je Person, abweichende Öffnungstage und Feiertage
- **Abwesenheit:** Urlaubsplanung mit Auswirkungsanalyse und Alternativvorschlägen, Sperren, Krankenstand
- **Auswerten:** Stundenkonten, Fairness, Personalbedarf, Wochenverlauf; Zeiterfassung mit mehreren Buchungen pro Tag und CSV-Export
- **Mehrere Filialen**, alle Daten lokal in SQLite, tägliche Sicherung mit Wiederherstellen, Selbst-Update über GitHub

### Tastenkürzel

| Taste | Wirkung |
|---|---|
| Strg+1 … 9 | Cockpit, Wochenplan, Tagesansicht, Einzelplan, Zeiterfassung, Urlaub, Auswertung, Mitarbeiter, Regeln |
| Alt+← / Alt+→ | Zeitraum zurück / vor (Wochenplan, Tagesansicht, Einzelplan, Zeiterfassung) |
| Strg+Pos1 | auf heute springen |
| Strg+Z / Strg+Y | Änderung im Wochenplan rückgängig / wiederholen |

## Aufbau

| Projekt | Zweck |
|---|---|
| `src/Pepout.Core` | Domänenmodell und Regeln (z. B. Ruhezeiten) – keine UI/DB-Abhängigkeit |
| `src/Pepout.Data` | EF Core + SQLite (`%AppData%\PEPOUT\pepout.db`) |
| `src/Pepout.App` | WPF-UI (MVVM), Logging (Serilog), Auto-Update (Velopack) |
| `tests/Pepout.Core.Tests` | xUnit-Tests für Regeln und Planungslogik |
| `tests/Pepout.App.Tests` | Ablauf- und Seitentests mit echten ViewModels, Wegwerf-Datenbank und Prüfung auf Bindungsfehler |

## Entwickeln

```powershell
dotnet build
dotnet test
dotnet run --project src/Pepout.App
```

## Release & Auto-Update

1. Tag setzen und pushen: `git tag v0.2.0; git push --tags`
2. GitHub Actions baut, testet und veröffentlicht Installer + Update-Pakete als Release.
3. Installierte Apps prüfen beim Start auf neue Releases und bieten das Update an.

Nutzerdaten liegen unter `%AppData%\PEPOUT` und bleiben bei Updates erhalten.

## Lizenz

Copyright (c) 2026 Maurice Steenborg. Alle Rechte vorbehalten – siehe [LICENSE](LICENSE).
