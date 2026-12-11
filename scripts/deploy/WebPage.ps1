#requires -Version 5.1
# Opens TechMES in Edge app mode from the interactive Plant SCADA session.
$ErrorActionPreference = 'Stop'
$techmesUrl = 'https://techmes.com:7163' # Maintenance profile
$launcherDir = Join-Path $env:LOCALAPPDATA 'TechMES'
$profileDir = Join-Path $launcherDir 'EdgeProfile'
$mutex = $null
$locked = $false

try {
    # Serialize launches from repeated clicks in this Windows session.
    $mutex = [Threading.Mutex]::new($false, 'Local\PlantSCADA_OpenTechMES')
    try { $locked = $mutex.WaitOne(20000) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Timed out waiting for the TechMES window launcher.' }

    if (-not ('TechMESWebPageWindow' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class TechMESWebPageWindow
{
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static bool HasProfile(string commandLine, string profile)
    {
        int count;
        var argv = CommandLineToArgvW(commandLine, out count);
        if (argv == IntPtr.Zero)
            return false;

        try
        {
            bool matches = false;
            for (int i = 1; i < count; i++)
            {
                string argument = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                if (argument.StartsWith("--type=", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (string.Equals(argument, "--user-data-dir=" + profile, StringComparison.OrdinalIgnoreCase))
                    matches = true;
            }
            return matches;
        }
        finally { LocalFree(argv); }
    }

    public static IntPtr FindWindow(uint[] processIds)
    {
        if (processIds.Length == 0)
            return IntPtr.Zero;

        IntPtr result = IntPtr.Zero;
        var className = new StringBuilder(64);
        EnumWindows((hwnd, _) =>
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            // GW_OWNER = 4: skip windows owned by the main Edge window.
            if (Array.IndexOf(processIds, pid) < 0 || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero)
                return true;

            className.Clear();
            GetClassName(hwnd, className, className.Capacity);
            if (className.ToString() != "Chrome_WidgetWin_1")
                return true;

            result = hwnd;
            return false;
        }, IntPtr.Zero);
        return result;
    }

    public static bool Restore(IntPtr hwnd)
    {
        // Let Windows restore the previous size and position via SC_RESTORE.
        return PostMessage(hwnd, 0x0112, new IntPtr(0xF120), IntPtr.Zero);
    }

    public static bool Maximize(IntPtr hwnd) { return ShowWindowAsync(hwnd, 3); }
}
'@
    }

    $sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId

    function Get-TechMESProcessIds {
        Get-CimInstance Win32_Process -Filter "Name = 'msedge.exe' AND SessionId = $sessionId" -OperationTimeoutSec 3 |
            Where-Object { $_.CommandLine -and [TechMESWebPageWindow]::HasProfile($_.CommandLine, $profileDir) } |
            ForEach-Object { [uint32]$_.ProcessId }
    }

    function Show-TechMESWindow([IntPtr]$Window, [bool]$NewWindow) {
        if ($NewWindow -and -not [TechMESWebPageWindow]::Maximize($Window)) {
            throw 'Could not maximize the new TechMES window.'
        }
        if (!$NewWindow -and [TechMESWebPageWindow]::IsIconic($Window) -and -not [TechMESWebPageWindow]::Restore($Window)) {
            throw 'Could not restore the minimized TechMES window.'
        }

        # Restore and maximize are asynchronous. Activate only once the window is visible.
        $wait = [Diagnostics.Stopwatch]::StartNew()
        do {
            if (![TechMESWebPageWindow]::IsIconic($Window) -and (!$NewWindow -or [TechMESWebPageWindow]::IsZoomed($Window))) {
                if ([TechMESWebPageWindow]::GetForegroundWindow() -eq $Window -or [TechMESWebPageWindow]::SetForegroundWindow($Window)) {
                    return
                }
            }
            Start-Sleep -Milliseconds 50
        } while ($wait.ElapsedMilliseconds -lt 1200)

        throw 'Windows did not put the TechMES window in the foreground at the requested size.'
    }

    $processIds = [uint32[]]@(Get-TechMESProcessIds)
    $hwnd = [TechMESWebPageWindow]::FindWindow($processIds)
    if ($hwnd -ne [IntPtr]::Zero) {
        Show-TechMESWindow $hwnd $false
        return
    }

    $edgeExe = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, $env:LOCALAPPDATA) |
        Where-Object { $_ } |
        ForEach-Object { Join-Path $_ 'Microsoft\Edge\Application\msedge.exe' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if (!$edgeExe) { throw 'Microsoft Edge (msedge.exe) was not found.' }

    New-Item -ItemType Directory -Path $profileDir -Force | Out-Null
    $arguments = '--user-data-dir="{0}" --app="{1}" --start-maximized --no-first-run' -f $profileDir, $techmesUrl
    $edge = Start-Process -FilePath $edgeExe -ArgumentList $arguments -PassThru
    $processIds = [uint32[]]@($processIds + [uint32]$edge.Id)
    $wait = [Diagnostics.Stopwatch]::StartNew()
    $nextLookup = 1000
    do {
        $hwnd = [TechMESWebPageWindow]::FindWindow($processIds)
        if ($hwnd -ne [IntPtr]::Zero) {
            Show-TechMESWindow $hwnd $true
            return
        }

        # Edge may hand off the launch to another PID using the same profile.
        if ($wait.ElapsedMilliseconds -ge $nextLookup) {
            $processIds = [uint32[]]@(Get-TechMESProcessIds)
            $nextLookup = $wait.ElapsedMilliseconds + 1000
        }
        Start-Sleep -Milliseconds 150
    } while ($wait.ElapsedMilliseconds -lt 12000)

    throw 'Microsoft Edge did not open a TechMES window within the startup timeout.'
}
catch {
    $message = $_.Exception.Message
    try {
        New-Item -ItemType Directory -Path $launcherDir -Force | Out-Null
        Add-Content -LiteralPath (Join-Path $launcherDir 'WebPage.log') -Encoding UTF8 -Value "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $message"
    }
    catch { Write-Warning ('Could not write WebPage.log: ' + $_.Exception.Message) }
    Write-Error $message -ErrorAction Continue
    exit 1
}
finally {
    if ($locked) { $mutex.ReleaseMutex() }
    if ($null -ne $mutex) { $mutex.Dispose() }
}
