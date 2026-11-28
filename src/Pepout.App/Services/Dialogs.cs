using System.Windows;

namespace Pepout.App.Services;

/// <summary>Zentrale Stelle für Rückfragen. Tests ersetzen <see cref="Show"/>, damit kein Fenster auf eine Eingabe wartet.</summary>
public static class Dialogs
{
    public static Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult> Show { get; set; } =
        (text, caption, buttons, image) => MessageBox.Show(text, caption, buttons, image);

    /// <summary>Texteingabe (Titel, Frage, Vorgabe, Platzhalter); null bei Abbruch.</summary>
    public static Func<string, string, string, string, string?> AskText { get; set; } =
        (title, prompt, initial, placeholder) => PromptWindow.AskText(title, prompt, initial, placeholder);
}
