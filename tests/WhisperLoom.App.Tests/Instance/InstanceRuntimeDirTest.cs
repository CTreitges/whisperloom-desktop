using System.Runtime.Versioning;
using WhisperLoom.App.Instance;

namespace WhisperLoom.App.Tests.Instance;

/// <summary>
/// TS-WLINUX (WLD-P2-24 Detail 4): Socket-Ordner unter Linux. <c>XDG_RUNTIME_DIR</c> gilt nur, wenn er schon privat ist (eigener
/// Ordner, 700); seine Rechte ändert die App nie. Sonst und ohne ihn der Ausweichordner: Gehört
/// <c>/tmp/whisperloom-&lt;user&gt;</c> jemand anderem oder ist er ein Symlink, nimmt die App einen eigenen Ausweichordner
/// mit 700 statt abzustürzen oder einen fremden Ordner zu benutzen.
/// </summary>
// Unter Windows überspringt LinuxOnly() jeden Fall mit Unix-Rechten.
[UnsupportedOSPlatform("windows")]
public sealed class InstanceRuntimeDirTest : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wl-rt-" + Guid.NewGuid().ToString("N"));

    public InstanceRuntimeDirTest()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    private string Candidate => Path.Combine(_root, "whisperloom-user");

    private string Fallback => Path.Combine(_root, "home", ".cache", "whisperloom-run");

    private static void LinuxOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-Socket-Ordner nur unter Linux");
        Assert.SkipWhen(Environment.UserName == "root", "als root gelingt chmod auf fremde Ordner; der Test braucht einen normalen Benutzer");
    }

    private string Xdg => Path.Combine(_root, "xdg");

    private void CreateXdg(UnixFileMode mode)
    {
        Directory.CreateDirectory(Xdg);
        File.SetUnixFileMode(Xdg, mode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/.")]
    public void Uses_a_private_xdg_runtime_dir(string suffix)
    {
        LinuxOnly();
        CreateXdg(OwnerOnly);

        Assert.Equal(Xdg, InstanceEndpoint.RuntimeDir(Xdg + suffix, Candidate, Fallback, isRoot: false));
        Assert.False(Directory.Exists(Candidate));
    }

    // Nur prüfen: Ein selbst gesetzter Ordner behält seine Rechte, die App weicht aus. Oktal 755, 750, 701, 777, 1777, 500.
    [Theory]
    [InlineData(OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute)]
    [InlineData(OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute)]
    [InlineData(OwnerOnly | UnixFileMode.OtherExecute)]
    [InlineData((UnixFileMode)0x1FF)]
    [InlineData((UnixFileMode)0x3FF)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserExecute)]
    public void Xdg_runtime_dir_with_other_rights_is_neither_used_nor_changed(UnixFileMode mode)
    {
        LinuxOnly();
        CreateXdg(mode);

        Assert.Equal(Candidate, InstanceEndpoint.RuntimeDir(Xdg, Candidate, Fallback, isRoot: false));
        Assert.Equal(mode, File.GetUnixFileMode(Xdg));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Candidate));
    }

    // Fremder Besitzer: /root (700) lässt sich nicht öffnen, /usr (755) schon.
    [Theory]
    [InlineData("/root")]
    [InlineData("/usr")]
    [InlineData("/gibt-es-nicht")]
    [InlineData("")]
    public void Foreign_or_missing_xdg_runtime_dir_is_not_used(string dir)
    {
        LinuxOnly();
        Assert.Equal(Candidate, InstanceEndpoint.RuntimeDir(dir, Candidate, Fallback, isRoot: false));
        Assert.False(Directory.Exists("/gibt-es-nicht"));
    }

    // Mit Schrägstrich am Ende folgte open trotz O_NOFOLLOW dem Link.
    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/.")]
    public void Symlinked_xdg_runtime_dir_is_not_followed(string suffix)
    {
        LinuxOnly();
        var target = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(target);
        File.SetUnixFileMode(target, OwnerOnly);
        Directory.CreateSymbolicLink(Xdg, target);

        Assert.Equal(Candidate, InstanceEndpoint.RuntimeDir(Xdg + suffix, Candidate, Fallback, isRoot: false));
    }

    // In einem Elternordner, den jeder ohne Sticky-Bit beschreiben darf, könnte ein anderer Benutzer den Eintrag austauschen.
    [Fact]
    public void Xdg_runtime_dir_in_a_world_writable_parent_is_not_used()
    {
        LinuxOnly();
        var parent = Path.Combine(_root, "open");
        var dir = Path.Combine(parent, "xdg");
        Directory.CreateDirectory(dir);
        File.SetUnixFileMode(dir, OwnerOnly);
        File.SetUnixFileMode(parent, (UnixFileMode)0x1FF);

        Assert.Equal(Candidate, InstanceEndpoint.RuntimeDir(dir, Candidate, Fallback, isRoot: false));
    }

    [Fact]
    public void Creates_the_tmp_dir_with_owner_only_rights()
    {
        LinuxOnly();
        Assert.Equal(Candidate, InstanceEndpoint.RuntimeDir(null, Candidate, Fallback, isRoot: false));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Candidate));
    }

    [Fact]
    public void Own_tmp_dir_with_loose_rights_is_tightened()
    {
        LinuxOnly();
        Directory.CreateDirectory(Candidate);
        File.SetUnixFileMode(Candidate, OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead
            | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);

        Assert.Equal(Candidate, InstanceEndpoint.RuntimeDir(null, Candidate, Fallback, isRoot: false));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Candidate));
    }

    // Fremder Besitzer: /usr gehört root (755); chmod gelingt einem normalen Benutzer nicht. Vorher: UnauthorizedAccessException.
    [Fact]
    public void Foreign_owned_tmp_dir_is_not_used_but_a_private_fallback()
    {
        LinuxOnly();
        var dir = InstanceEndpoint.RuntimeDir(null, "/usr", Fallback, isRoot: false);

        Assert.Equal(Fallback, dir);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Fallback));
    }

    // Symlink eines anderen auf einen Ordner, den er lesen kann: nie folgen, nie dessen Rechte ändern.
    [Fact]
    public void Symlinked_tmp_dir_is_not_followed()
    {
        LinuxOnly();
        var target = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(target);
        File.SetUnixFileMode(target, OwnerOnly | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        Directory.CreateSymbolicLink(Candidate, target);

        Assert.Equal(Fallback, InstanceEndpoint.RuntimeDir(null, Candidate, Fallback, isRoot: false));
        Assert.Equal(OwnerOnly | UnixFileMode.OtherRead | UnixFileMode.OtherExecute, File.GetUnixFileMode(target));
    }

    // root: chmod gelingt auch auf fremden Ordnern, beweist also keinen Besitz → /tmp gar nicht erst benutzen.
    [Fact]
    public void Root_never_uses_the_shared_tmp_dir()
    {
        LinuxOnly();
        Assert.Equal(Fallback, InstanceEndpoint.RuntimeDir(null, Candidate, Fallback, isRoot: true));
        Assert.False(Directory.Exists(Candidate));
    }

    [Fact]
    public void Unusable_fallback_ends_with_a_clear_message()
    {
        LinuxOnly();
        var e = Assert.Throws<IOException>(() => InstanceEndpoint.RuntimeDir(null, "/usr", "/usr/share", isRoot: false));
        Assert.Contains("/usr/share", e.Message);
        Assert.Contains("XDG_RUNTIME_DIR", e.Message);
    }
}
