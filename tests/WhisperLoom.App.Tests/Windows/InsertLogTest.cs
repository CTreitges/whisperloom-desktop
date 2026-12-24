using System.Diagnostics;
using System.Runtime.InteropServices;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;

namespace WhisperLoom.App.Tests.Windows;

/// <summary>
/// Datenschutztext der App: Im Log steht das Programm, in das eingefügt wird, und nie Diktattext. Die Logzeile beim Einfügen
/// enthält darum weder Fenstertitel noch Pfad.
/// </summary>
public sealed class InsertLogTest : IDisposable
{
    private const string Title = "Geheim-Brief.docx";

    private readonly string _dir = Directory.CreateTempSubdirectory("wl-insertlog-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Logzeile_beim_Einfuegen_nennt_nur_Programm_und_Metadaten()
    {
        var rig = new InsertRig();
        var outcome = await rig.Inserter.InsertAsync(42, "Hallo", InsertMode.Paste, false, CancellationToken.None);

        var line = Write(outcome, rig.Inserter.LastReport);

        // Die ganze Zeile: Ein neues Feld (etwa ein Titel) fällt hier auf.
        Assert.Matches(@"^\S+ insert status=Pasted process=proc-42 sameTarget=True focusClass=Edit controlChars=0$", line);
    }

    /// <summary>Mit einem echten, unsichtbaren Fenster: der Name kommt ohne Pfad und Endung, der Titel kommt nicht vor.</summary>
    [Fact]
    public void Echtes_Fenster_liefert_den_Programmnamen_ohne_Pfad_und_Titel()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Fenster-Abfragen gibt es nur unter Windows");
        if (!OperatingSystem.IsWindows()) return; // für die Plattform-Prüfung des Compilers
        var window = CreateWindowExW(0, "STATIC", Title, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, window);
        try
        {
            var windows = new Win32Windows();
            Assert.Equal(Title, Win32Windows.Title(window)); // der Titel wäre lesbar
            using var self = Process.GetCurrentProcess();

            var line = Write(InsertOutcome.Pasted, new InsertReport(window, window, windows.ProcessName(window), windows.FocusClass(window)));

            Assert.Contains($" process={self.ProcessName} ", line, StringComparison.Ordinal);
            Assert.DoesNotContain(Title, line, StringComparison.Ordinal);
            Assert.DoesNotContain('\\', line);
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    /// <summary>Hilfe und Einstellungen sagen wörtlich dasselbe, und das Programm steht dabei (Wortlaut von Christof, 24.12.2026).</summary>
    [Theory]
    [InlineData("de", "Logs enthalten nur Metadaten (zum Beispiel Dauer, Anbieter, Status, Programm, in das eingefügt wird, Fehlerklasse oder -code) – nie Diktattext.")]
    [InlineData("en", "Logs only contain metadata (for example duration, provider, status, the program the text goes into, error class or code) – never dictated text.")]
    public void Datenschutztexte_nennen_das_Programm(string language, string sentence)
    {
        var texts = Loc.LoadTable(language);

        Assert.Contains(sentence, texts["Settings_PrivacyNote"], StringComparison.Ordinal);
        Assert.Contains(sentence, texts["Help_privacy_Body"], StringComparison.Ordinal);
    }

    private string Write(InsertOutcome outcome, InsertReport? report)
    {
        var log = new AppLog(_dir);
        InsertLog.Write(log, outcome, report, 0);
        return Assert.Single(File.ReadAllLines(log.FilePath));
    }

#pragma warning disable SYSLIB1054 // DllImport reicht hier; LibraryImport bräuchte AllowUnsafeBlocks.
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
#pragma warning restore SYSLIB1054
}
