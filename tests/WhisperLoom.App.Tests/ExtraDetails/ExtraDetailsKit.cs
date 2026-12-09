using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.ViewModels;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>Hilfen der EXTRA-DETAILS-Tests: was ein Steuerelement sichtbar als Text zeigt.</summary>
internal static class ExtraDetailsKit
{
    /// <summary>Text eines TextBlocks so, wie er gerendert wird (auch Läufe, z. B. Tastenkappen in <c>KeycapText</c>).</summary>
    public static string Shown(TextBlock block) =>
        block.Inlines is { Count: > 0 } inlines ? string.Concat(inlines.OfType<Run>().Select(r => r.Text)) : block.Text ?? "";

    /// <summary>Alle sichtbaren Texte unterhalb von <paramref name="root"/>.</summary>
    public static List<string> Texts(Control root) =>
        [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(Shown)];

    /// <summary>Beschreibung (zweite Zeile) des Optionsfelds mit diesem Wert, so wie sie gerendert ist.</summary>
    public static string Description(OptionGroup group, string value)
    {
        var button = group.Buttons.Single(b => b.DataContext is Choice c && c.Value == value);
        return Texts(button).Last();
    }
}
