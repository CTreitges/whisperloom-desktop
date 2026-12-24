using System.Diagnostics.CodeAnalysis;

namespace WhisperLoom.Core.Api;

/// <summary>
/// <see cref="Uri.TryCreate(string, UriKind, out Uri)"/> für eingetippte und fremde Adressen, ohne Ausnahme. .NET wirft an zwei
/// Schrägstrichen mit einem unsichtbaren Richtungszeichen dahinter (<c>//\u202E</c>) eine <see cref="IndexOutOfRangeException"/>,
/// statt false zu melden: Eine solche Adresse in einer Datei beendete <c>import</c>, in den Einstellungen den Start.
/// </summary>
public static class AbsoluteUri
{
    /// <summary>false = keine absolute Adresse, auch wenn .NET daran scheitert.</summary>
    public static bool TryCreate([NotNullWhen(true)] string? text, [NotNullWhen(true)] out Uri? uri)
    {
        try
        {
            return Uri.TryCreate(text, UriKind.Absolute, out uri);
        }
        catch (IndexOutOfRangeException)
        {
            uri = null;
            return false;
        }
    }
}
