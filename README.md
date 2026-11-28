# PEPOUT – Personalverwaltung und Dienstplan

Windows-Desktop-App (C# / .NET 10 / WPF) zur Dienstplanerstellung und Personalverwaltung. Pläne sind für den Druck auf A3 quer ausgelegt.

## Funktionen

- **Planen:** Wochenplan mit Live-Prüfung, Tagesansicht, Einzelplan (4–12 Wochen oder Jahr), Standardwochen A/B und eigene Vorlagen, Wünsche, Tauschbörse, Rückgängig/Wiederholen, Dienste tauschen, Veröffentlichen mit Änderungsmarkierung, **Automatisch füllen** mit drei Varianten und Kennzahlen
- **Regeln:** 16 Prüfungen einstellbar, eigene Regeln (Fähigkeit/Besetzung mindestens, höchstens abwesend), verbindliche Regeln je Person, abweichende Öffnungstage und Feiertage, Qualifikationen mit Ablaufdatum
- **Abwesenheit:** Urlaubsplanung mit Auswirkungsanalyse und Alternativvorschlägen, Sperren, Krankenstand
- **Auswerten:** Stundenkonten, Fairness, Personalbedarf, Wochenverlauf, Vorjahres- und Filialvergleich; Szenario „Was wäre, wenn jemand ausfällt?“
- **Zeit und Geld:** Zeiterfassung mit mehreren Buchungen pro Tag, Abrechnung mit Zuschlägen, Kosten, Budget und Verdienstgrenzen, Vertragshistorie, Lohn-Export (CSV)
- **Weitergeben:** Aushang und Einzelplan als Druck, PDF (Vektor: scharf in jeder Größe, Text durchsuchbar) oder Bild; Wochenbericht für die Leitung als PDF; Einzelplan als Kalenderdatei (.ics)
- **Sicherheit beim Import:** Prüfbericht vor der Übernahme (neue Personen, doppelte Namen, auffällige Zeiten) und automatische Sicherung vor Import und Filial-Löschung
- **Komfort:** Mehrfachauswahl im Plan (Umschalt+Pfeil/Klick, Entf, Strg+C/V), Krankmeldung bietet bei Lücke sofort Einspringer an; Navigation mit einklappbaren Gruppen, Windows-Meldungen bei wichtigen Hinweisen (je Hinweis höchstens einmal pro Tag, abschaltbar in den Einstellungen), automatischer hoher Kontrast bei aktivierter Windows-Einstellung
- **Betrieb:** Mehrere Filialen, Daten lokal in SQLite oder in einem gemeinsamen Ordner mehrerer Rechner, Benutzerkonten mit Rollen (Lesen/Planen/Leitung), Änderungsprotokoll, tägliche Sicherung mit Wiederherstellen, Datenbank-Prüfung, Diagnose-Paket, Import aus .ods und .xlsx, Selbst-Update über GitHub

### Tastenkürzel

| Taste | Wirkung |
|---|---|
| Strg+K | Befehlspalette: Seiten, Personen, „KW 24“ oder Datum eintippen |
| Strg+1 … 9 | Cockpit, Wochenplan, Tagesansicht, Einzelplan, Zeiterfassung, Urlaub, Auswertung, Mitarbeiter, Regeln |
| Alt+← / Alt+→ | Zeitraum zurück / vor (Wochenplan, Tagesansicht, Einzelplan, Zeiterfassung, Abrechnung) |
| Strg+Pos1 | auf heute springen |
| Strg+Z / Strg+Y | Änderung im Wochenplan rückgängig / wiederholen |
| Pfeiltasten | durch die Felder im Wochenplan und in den Standardwochen |

### Gemeinsames Planen auf mehreren Rechnern

Einstellungen › Daten & Update › „Datenordner ändern …“ verlegt die Datenbank in einen gemeinsamen Ordner (z. B. Netzlaufwerk). Jede laufende App zeigt, wer sonst noch geöffnet hat, und meldet Änderungen anderer Rechner mit „Neu laden“. Das ist ein Hinweis- und Warnsystem, keine automatische Zusammenführung: dieselbe Woche besser nicht gleichzeitig bearbeiten.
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
