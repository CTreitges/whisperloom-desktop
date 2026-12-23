using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace WhisperLoom.App.Tests.Security;

/// <summary>Führt einen Befehl in einer Windows-Pseudokonsole aus (kein Fenster) und liefert, was das Terminal bekommt.</summary>
// Doku: learn.microsoft.com/windows/console/creating-a-pseudoconsole-session (abgerufen 2026-12-23).
internal static class PseudoConsole
{
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const int StartfUseStdHandles = 0x100;
    private const nint ProcThreadAttributePseudoConsole = 0x00020016;

    public static async Task<string> RunAsync(string commandLine, CancellationToken ct)
    {
        using var input = new AnonymousPipeServerStream(PipeDirection.Out);
        await using var output = new AnonymousPipeServerStream(PipeDirection.In);
        Marshal.ThrowExceptionForHR(CreatePseudoConsole(new Coord { X = 200, Y = 60 }, input.ClientSafePipeHandle, output.ClientSafePipeHandle, 0, out var console));
        input.DisposeLocalCopyOfClientHandle();
        output.DisposeLocalCopyOfClientHandle();
        var screen = new MemoryStream();
        var reading = output.CopyToAsync(screen, CancellationToken.None); // endet mit ClosePseudoConsole
        try
        {
            using var process = Start(commandLine, console);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true); // nur der eigene Befehl
                throw;
            }
        }
        finally
        {
            ClosePseudoConsole(console);
        }
        await reading;
        return Encoding.UTF8.GetString(screen.ToArray());
    }

    private static Process Start(string commandLine, nint console)
    {
        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size); // liefert nur die Größe
        var attributes = Marshal.AllocHGlobal(size);
        try
        {
            Check(InitializeProcThreadAttributeList(attributes, 1, 0, ref size));
            Check(UpdateProcThreadAttribute(attributes, 0, ProcThreadAttributePseudoConsole, console, nint.Size, 0, 0));
            var startup = new StartupInfoEx { Attributes = attributes };
            startup.Info.Size = Marshal.SizeOf<StartupInfoEx>();
            startup.Info.Flags = StartfUseStdHandles; // leere Handles: nicht die umgeleiteten des Testlaufs erben
            Check(CreateProcessW(null, new StringBuilder(commandLine), 0, 0, false, ExtendedStartupInfoPresent, 0, null, ref startup, out var info));
            try
            {
                return Process.GetProcessById(info.ProcessId);
            }
            finally
            {
                DeleteProcThreadAttributeList(attributes);
                CloseHandle(info.Thread);
                CloseHandle(info.Process);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static void Check(bool ok)
    {
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Coord
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, ReservedSize;
        public nint ReservedBytes, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo Info;
        public nint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

#pragma warning disable SYSLIB1054 // DllImport reicht hier; LibraryImport bräuchte AllowUnsafeBlocks (wie Program.cs).
    [DllImport("kernel32.dll")]
    private static extern int CreatePseudoConsole(Coord size, SafeHandle input, SafeHandle output, uint flags, out nint console);

    [DllImport("kernel32.dll")]
    private static extern void ClosePseudoConsole(nint console);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string? application, StringBuilder commandLine, nint processAttributes, nint threadAttributes,
        bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfoEx startup, out ProcessInformation info);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
#pragma warning restore SYSLIB1054
}
