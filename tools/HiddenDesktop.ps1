# Dot-source this file, then start a program on a private Windows desktop (WinSta0\<name>): its window never appears on the
# user's screen (the window at --position 9000,9000 was still clamped into a screen corner). Godot renders there and the
# in-engine screenshots (--shot) work. Same mechanism as SkyrimDecomp tools/capture/deskrun.py (CreateDesktopW + STARTUPINFO.lpDesktop).
#   . "$PSScriptRoot\HiddenDesktop.ps1"
#   $p = Start-Hidden $exe $argList $stdoutLog $stderrLog      # returns a System.Diagnostics.Process (WaitForExit / Kill / HasExited)
# The environment and the current directory are inherited.

if (-not ('SeaDogs.DeskRun' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace SeaDogs {
public static class DeskRun {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SI { public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [StructLayout(LayoutKind.Sequential)] struct SA { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, IntPtr dev, IntPtr mode, int flags, uint access, IntPtr sa);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string f, uint access, uint share, ref SA sa, uint disp, uint attr, IntPtr tmpl);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string cwd, ref SI si, out PI pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static IntPtr desk = IntPtr.Zero;      // kept open for the life of the PowerShell process: the desktop lives while a handle to it does

    public static int Start(string cmdLine, string cwd, string outLog, string errLog, string desktop)
    {
        if (desk == IntPtr.Zero) desk = CreateDesktopW(desktop, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desk == IntPtr.Zero) throw new Exception("CreateDesktop failed " + Marshal.GetLastWin32Error());
        var sa = new SA { nLength = Marshal.SizeOf(typeof(SA)), bInheritHandle = true };
        IntPtr hOut = CreateFileW(outLog, 0x40000000, 3, ref sa, 2, 0x80, IntPtr.Zero), hErr = CreateFileW(errLog, 0x40000000, 3, ref sa, 2, 0x80, IntPtr.Zero);
        var si = new SI { cb = Marshal.SizeOf(typeof(SI)), lpDesktop = "WinSta0\\" + desktop, dwFlags = 0x100, hStdOutput = hOut, hStdError = hErr };
        PI pi;
        bool ok = CreateProcessW(null, new System.Text.StringBuilder(cmdLine), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, cwd, ref si, out pi);
        int err = Marshal.GetLastWin32Error();
        CloseHandle(hOut); CloseHandle(hErr);
        if (!ok) throw new Exception("CreateProcess failed " + err);
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        return pi.dwProcessId;
    }
}
}
'@
}

function Start-Hidden([string]$Exe, [string[]]$ArgList, [string]$OutLog, [string]$ErrLog, [string]$Desktop = 'seadogs_tests') {
    $cmd = "`"$Exe`" " + ($ArgList -join ' ')        # joined like Start-Process -ArgumentList does (callers quote paths with spaces themselves)
    $id = [SeaDogs.DeskRun]::Start($cmd, (Get-Location).Path, $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutLog), $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ErrLog), $Desktop)
    $p = [System.Diagnostics.Process]::GetProcessById($id)
    $null = $p.Handle      # open the handle now, so WaitForExit still works if the process ends quickly
    return $p
}
