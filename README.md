# PEPOUT – Personalverwaltung und Dienstplan

Windows-Desktop-App (C# / .NET 10 / WPF) zur Dienstplanerstellung und Personalverwaltung. Pläne sind für den Druck auf A3 quer ausgelegt.

## Aufbau

| Projekt | Zweck |
|---|---|
| `src/Pepout.Core` | Domänenmodell und Regeln (z. B. Ruhezeiten) – keine UI/DB-Abhängigkeit |
| `src/Pepout.Data` | EF Core + SQLite (`%AppData%\PEPOUT\pepout.db`) |
| `src/Pepout.App` | WPF-UI (MVVM), Logging (Serilog), Auto-Update (Velopack) |
| `tests/Pepout.Core.Tests` | xUnit-Tests |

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
