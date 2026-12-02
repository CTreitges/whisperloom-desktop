using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using WhisperLoom.App.Instance;

namespace WhisperLoom.App.Tests.Instance;

/// <summary>
/// Todo 01a1ca1a-7fdf (Härtung Socket-Ordner): Prüfung und chmod laufen am selben Datei-Deskriptor, nicht über den Pfad.
/// Ein Eintrag, der zwischen Prüfen und chmod gegen einen Symlink getauscht wird, darf das Link-Ziel nie verändern;
/// ein fremd-schreibbarer Elternordner ohne Sticky-Bit zählt nicht als privat; „kein privater Ordner“ endet in der CLI
/// mit einer klaren Meldung und Exit 1 statt mit einem Absturz.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class InstanceRuntimeDirRaceTest : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode Open755 = OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wl-race-" + Guid.NewGuid().ToString("N"));

    public InstanceRuntimeDirRaceTest()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        foreach (var dir in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetUnixFileMode(dir, OwnerOnly);
            }
            catch (IOException)
            {
            }
        }
        Directory.Delete(_root, recursive: true);
    }

    private static void LinuxOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-Socket-Ordner nur unter Linux");
        Assert.SkipWhen(Environment.UserName == "root", "als root gelingt chmod auf fremde Ordner; der Test braucht einen normalen Benutzer");
    }

    // Wettlauf: ein zweiter Thread tauscht den Kandidaten laufend zwischen echtem Ordner und Symlink auf einen offenen
    // Ordner (755). Mit Prüfung über den Pfad setzt chmod irgendwann das Link-Ziel auf 700; am Deskriptor nie.
    [Fact]
    public async Task Swapping_the_entry_for_a_symlink_never_changes_the_link_target()
    {
        LinuxOnly();
        var parent = Path.Combine(_root, "shared");
        Directory.CreateDirectory(parent);
        var candidate = Path.Combine(parent, "whisperloom-user");
        var fallback = Path.Combine(_root, "home", ".cache", "whisperloom-run");
        var victim = Path.Combine(_root, "victim");
        Directory.CreateDirectory(victim);
        File.SetUnixFileMode(victim, Open755);

        using var stop = new CancellationTokenSource();
        var swapper = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    Directory.CreateDirectory(candidate);
                    Thread.SpinWait(50);
                    Directory.Delete(candidate);
                    Directory.CreateSymbolicLink(candidate, victim);
                    Thread.SpinWait(50);
                    File.Delete(candidate);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        });

        var watch = Stopwatch.StartNew();
        var changed = false;
        while (watch.Elapsed < TimeSpan.FromSeconds(3) && !changed)
        {
            var dir = InstanceEndpoint.RuntimeDir(null, candidate, fallback, isRoot: false);
            Assert.True(dir == candidate || dir == fallback, dir);
            changed = File.GetUnixFileMode(victim) != Open755;
        }
        stop.Cancel();
        await swapper;

        Assert.False(changed, "chmod ist dem Symlink gefolgt und hat das Link-Ziel auf 700 gesetzt");
    }

    // $TMPDIR auf einen Ordner, den jeder beschreiben darf, ohne Sticky-Bit: dort kann ein anderer Benutzer den eigenen
    // Eintrag umbenennen und ersetzen → nicht benutzen, sondern den Ausweichordner.
    [Fact]
    public void World_writable_parent_without_sticky_bit_is_not_private()
    {
        LinuxOnly();
        var parent = Path.Combine(_root, "open-tmp");
        Directory.CreateDirectory(parent);
        File.SetUnixFileMode(parent, OwnerOnly | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute | UnixFileMode.OtherRead | UnixFileMode.GroupRead);
        var candidate = Path.Combine(parent, "whisperloom-user");
        var fallback = Path.Combine(_root, "home", ".cache", "whisperloom-run");

        Assert.Equal(fallback, InstanceEndpoint.RuntimeDir(null, candidate, fallback, isRoot: false));
    }

    // Gegenprobe: derselbe Ordner mit Sticky-Bit (wie /tmp) ist in Ordnung.
    [Fact]
    public void World_writable_parent_with_sticky_bit_is_fine()
    {
        LinuxOnly();
        var parent = Path.Combine(_root, "sticky-tmp");
        Directory.CreateDirectory(parent);
        File.SetUnixFileMode(parent, OwnerOnly | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute | UnixFileMode.StickyBit);
        var candidate = Path.Combine(parent, "whisperloom-user");
        var fallback = Path.Combine(_root, "home", ".cache", "whisperloom-run");

        Assert.Equal(candidate, InstanceEndpoint.RuntimeDir(null, candidate, fallback, isRoot: false));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(candidate));
    }

    [Theory]
    [InlineData(UnixFileMode.UserWrite, true)]
    [InlineData(UnixFileMode.UserWrite | UnixFileMode.GroupWrite, true)]
    [InlineData(UnixFileMode.UserWrite | UnixFileMode.OtherWrite, false)]
    [InlineData(UnixFileMode.UserWrite | UnixFileMode.OtherWrite | UnixFileMode.StickyBit, true)]
    public void Parent_keeps_entries_only_when_others_cannot_rename_them(UnixFileMode mode, bool keeps)
    {
        Assert.Equal(keeps, InstanceEndpoint.ParentKeepsEntries(mode));
    }

    // Werte aus den Kernel-Headern: arm/arm64 eigene, x86/x64/riscv64/loongarch64 asm-generic; Unbekanntes → null.
    [Theory]
    [InlineData(System.Runtime.InteropServices.Architecture.Arm64, 0x4000 | 0x8000 | 0x80000)]
    [InlineData(System.Runtime.InteropServices.Architecture.Arm, 0x4000 | 0x8000 | 0x80000)]
    [InlineData(System.Runtime.InteropServices.Architecture.X64, 0x10000 | 0x20000 | 0x80000)]
    [InlineData(System.Runtime.InteropServices.Architecture.RiscV64, 0x10000 | 0x20000 | 0x80000)]
    [InlineData(System.Runtime.InteropServices.Architecture.Ppc64le, null)]
    [InlineData(System.Runtime.InteropServices.Architecture.S390x, null)]
    public void Open_flags_per_architecture(System.Runtime.InteropServices.Architecture arch, int? flags)
    {
        Assert.Equal(flags, InstanceEndpoint.OpenDirNoFollowFlags(arch, isLinux: true));
    }

    [Fact]
    public void Open_flags_only_for_linux()
    {
        Assert.Null(InstanceEndpoint.OpenDirNoFollowFlags(System.Runtime.InteropServices.Architecture.X64, isLinux: false));
    }

    // Echte Naht: die CLI ohne XDG_RUNTIME_DIR, TMPDIR und XDG_CACHE_HOME auf /usr (nicht beschreibbar) → kein privater
    // Socket-Ordner. Vorher: „Unhandled exception. System.IO.IOException“ und Abbruch per Signal.
    [Fact]
    public async Task Cli_without_a_private_socket_dir_ends_with_a_clear_message()
    {
        LinuxOnly();
        var exe = Path.Combine(AppContext.BaseDirectory, "WhisperLoom");
        var psi = File.Exists(exe) ? new ProcessStartInfo(exe) : new ProcessStartInfo("dotnet") { ArgumentList = { Path.Combine(AppContext.BaseDirectory, "WhisperLoom.dll") } };
        foreach (var a in new[] { "status", "--data-dir", Path.Combine(_root, "data") })
        {
            psi.ArgumentList.Add(a);
        }
        psi.Environment.Remove("XDG_RUNTIME_DIR");
        psi.Environment["TMPDIR"] = "/usr";
        psi.Environment["XDG_CACHE_HOME"] = "/usr";
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardErrorEncoding = new UTF8Encoding(false);
        psi.UseShellExecute = false;
        using var process = Process.Start(psi)!;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(cts.Token);
        var stderr = process.StandardError.ReadToEndAsync(cts.Token);
        await process.WaitForExitAsync(cts.Token);
        var err = await stderr;
        await stdout;

        Assert.Equal(1, process.ExitCode);
        Assert.Contains("XDG_RUNTIME_DIR", err, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", err, StringComparison.Ordinal);
    }
}
