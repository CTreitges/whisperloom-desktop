using System.Diagnostics.CodeAnalysis;

namespace WhisperLoom.Core.Api;

/// <summary>
/// <see cref="Uri.TryCreate(string, UriKind, out Uri)"/> für eingetippte und fremde Adressen, ohne Ausnahme. .NET wirft an zwei
/// Schrägstrichen mit einem unsichtbaren Richtungszeichen dahinter (<c>//\u202E</c>) eine <see cref="IndexOutOfRangeException"/>,
/// statt false zu melden: Eine solche Adresse in einer Datei beendete <c>import</c>, in den Einstellungen den Start. An einem Namen
/// ohne DNS-Form (<c>server\uFF1A8000</c> mit breitem Doppelpunkt, <c>büro-.example</c>) wirft erst der Aufruf eine
/// <see cref="UriFormatException"/>.
/// </summary>
public static class AbsoluteUri
{
    /// <summary>false = keine absolute Adresse oder eine, die .NET nicht aufrufen kann.</summary>
    public static bool TryCreate([NotNullWhen(true)] string? text, [NotNullWhen(true)] out Uri? uri)
    {
        try
        {
            if (TryParse(text, out uri) && uri.IdnHost is not null)
            {
                return true;
            }
        }
        catch (UriFormatException)
        {
            // Name ohne DNS-Form
        }
        uri = null;
        return false;
    }

    /// <summary>
    /// Wie <see cref="TryCreate"/>, aber auch mit einem Namen ohne DNS-Form: zum Anzeigen und für Dateien. Frühere Versionen nahmen so eine
    /// Adresse in den Feldern an; lehnte der Import sie ab, kämen auf diesem Gerät auch neue Sperren der Firma nicht mehr an.
    /// </summary>
    internal static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out Uri? uri)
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
