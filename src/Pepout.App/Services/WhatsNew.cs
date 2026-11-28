namespace Pepout.App.Services;

/// <summary>Kurzer Überblick über Neuerungen, einmal nach jedem Update gezeigt. Beim Veröffentlichen einer Version oben ergänzen.</summary>
public static class WhatsNew
{
    public static readonly string Text =
        "• Navigation mit einklappbaren Gruppen\n" +
        "• Windows-Meldungen bei wichtigen Hinweisen (abschaltbar in den Einstellungen)\n" +
        "• PDF-Export mit durchsuchbarem Text\n" +
        "• Import-Prüfung: neue Personen, doppelte Namen und auffällige Zeiten vor der Übernahme\n" +
        "• Automatische Sicherung vor Import und vor dem Löschen einer Filiale\n" +
        "• Krankmeldung bietet bei entstehender Lücke sofort Einspringer an\n" +
        "• Vektor-PDF (scharf, klein, durchsuchbar) und Wochenbericht als PDF\n" +
        "• Mehrfachauswahl im Plan: Umschalt+Pfeil oder Umschalt+Klick, dann Entf oder Strg+C/V\n" +
        "• Hoher Kontrast folgt der Windows-Einstellung";

    /// <summary>Zeigt den Text, wenn die Version seit dem letzten Start gewechselt hat (nicht beim allerersten Start).</summary>
    public static string? ForVersion(string version, UiSettings ui)
    {
        if (ui.LastSeenVersion == version) return null;
        var first = string.IsNullOrEmpty(ui.LastSeenVersion);
        ui.LastSeenVersion = version;
        ui.Save();
        return first ? null : Text;
    }
}
