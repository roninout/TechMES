# Windows PowerShell 5.1. Maintenance installs this script in its private ProgramData directory.
[CmdletBinding()]
param([switch]$Register, [switch]$Manual)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$planPath = Join-Path $PSScriptRoot 'backup.json'
$lastRunPath = Join-Path $PSScriptRoot 'last-run.log'
$taskName = 'TechMES PostgreSQL Backup'

function Write-AtomicText([string]$Path, [string]$Text) {
    $tempPath = Join-Path $PSScriptRoot ([guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllText($tempPath, $Text, $utf8)
        if ([IO.File]::Exists($Path)) {
            [IO.File]::Replace($tempPath, $Path, [NullString]::Value)
        }
        else {
            [IO.File]::Move($tempPath, $Path)
        }
    }
    finally {
        [IO.File]::Delete($tempPath)
    }
}

function Read-PlanInput {
    [Console]::InputEncoding = $utf8
    [Console]::In.ReadToEnd() | ConvertFrom-Json
}

function Set-BackupTask {
    $plan = Read-PlanInput
    $clock = [datetime]::ParseExact($plan.Time, 'HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    $powerShellPath = Join-Path $PSHOME 'powershell.exe'
    $scriptPath = Join-Path $PSScriptRoot 'Backup-TechMESPostgreSql.ps1'
    $arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $scriptPath + '"'

    $action = New-ScheduledTaskAction -Execute $powerShellPath -Argument $arguments -WorkingDirectory $PSScriptRoot
    $trigger = New-ScheduledTaskTrigger -Daily -At ([datetime]::Today.Add($clock.TimeOfDay))
    $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -Disable:(-not $plan.Enabled)

    # LocalMachine allows SYSTEM to decrypt credentials supplied by an administrator.
    # Access to both the encrypted plan and temporary pgpass file is restricted by the directory ACL.
    $passfileBytes = $utf8.GetBytes($plan.Passfile + [Environment]::NewLine)
    $encrypted = [Security.Cryptography.ProtectedData]::Protect(
        $passfileBytes, $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
    $plan.Passfile = [Convert]::ToBase64String($encrypted)

    $previousPlan = if ([IO.File]::Exists($planPath)) { [IO.File]::ReadAllText($planPath) }
    Write-AtomicText $planPath ($plan | ConvertTo-Json -Depth 8)
    try {
        Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
            -Description 'Daily PostgreSQL TAR archives for TechMES' -Force | Out-Null
    }
    catch {
        if ($null -eq $previousPlan) { [IO.File]::Delete($planPath) }
        else { Write-AtomicText $planPath $previousPlan }
        throw
    }
}

function Invoke-PgTool([string]$Tool, [string[]]$Arguments) {
    # Windows PowerShell wraps native stderr in ErrorRecords. Trust the executable's exit code.
    $ErrorActionPreference = 'Continue'
    $messages = @(& $Tool @Arguments 2>&1)
    if ($LASTEXITCODE -ne 0) {
        $detail = ($messages | ForEach-Object { "$_" }) -join ' '
        throw "$(Split-Path $Tool -Leaf) ($LASTEXITCODE): $detail"
    }
}

function Export-Database($Plan, $Entry, [string]$ArchiveName) {
    $targetDirectory = Join-Path $Plan.Folder $Entry.Directory
    [IO.Directory]::CreateDirectory($targetDirectory) | Out-Null
    $archivePath = Join-Path $targetDirectory $ArchiveName
    if ([IO.File]::Exists($archivePath)) {
        return 'archive already exists'
    }

    $partial = Join-Path $targetDirectory ('.' + [guid]::NewGuid().ToString('N') + '.partial')
    $env:PGDATABASE = $Entry.Name
    $failures = @()
    try {
        foreach ($endpoint in $Plan.Endpoints) {
            $env:PGHOST = $endpoint.Host
            $env:PGPORT = "$($endpoint.Port)"
            $env:PGUSER = $endpoint.Username
            $env:PGSSLMODE = $endpoint.SslMode
            $env:PGSSLROOTCERT = $endpoint.RootCertificate
            $env:PGTARGETSESSIONATTRS = 'read-write'
            $env:PGCONNECT_TIMEOUT = '8'

            try {
                Invoke-PgTool (Join-Path $Plan.Binaries 'pg_dump.exe') @('--no-password', '--format=tar', "--file=$partial")
                Invoke-PgTool (Join-Path $Plan.Binaries 'pg_restore.exe') @('--list', $partial)
                [IO.File]::Move($partial, $archivePath)
                return "saved $ArchiveName from $($endpoint.Host):$($endpoint.Port)"
            }
            catch {
                $failures += "$($endpoint.Host):$($endpoint.Port) $($_.Exception.Message)"
                [IO.File]::Delete($partial)
            }
        }
        throw ($failures -join ' | ')
    }
    finally {
        [IO.File]::Delete($partial)
    }
}

$runLock = $null
try {
    [Console]::OutputEncoding = $utf8
    Add-Type -AssemblyName System.Security
    if ($Register) {
        Set-BackupTask
        exit 0
    }

    try {
        $runLock = [IO.File]::Open((Join-Path $PSScriptRoot 'run.lock'),
            [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    }
    catch {
        throw "Another backup may be running. Cannot acquire the backup lock: $($_.Exception.Message)"
    }

    if ($Manual) {
        # Manual settings arrive on stdin and are not written into the scheduled plan.
        $plan = Read-PlanInput
        $passfileBytes = $utf8.GetBytes($plan.Passfile + [Environment]::NewLine)
    }
    else {
        $plan = [IO.File]::ReadAllText($planPath) | ConvertFrom-Json
        if (-not $plan.Enabled) { exit 0 }
        $key = [Convert]::FromBase64String($plan.Passfile)
        $passfileBytes = [Security.Cryptography.ProtectedData]::Unprotect(
            $key, $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
    }
    $passfilePath = Join-Path $PSScriptRoot ([guid]::NewGuid().ToString('N') + '.pgpass')
    $started = Get-Date
    $format = if ($Manual) { 'yyyy-MM-dd_HH-mm-ss-fff' } else { 'yyyy-MM-dd' }
    $archiveName = $started.ToString($format, [Globalization.CultureInfo]::InvariantCulture) + '.tar'
    $mode = if ($Manual) { 'manual' } else { 'scheduled' }
    $runLog = @("$($started.ToString('yyyy-MM-dd HH:mm:ss')) ($mode)")
    $failed = $false
    try {
        [IO.File]::WriteAllBytes($passfilePath, $passfileBytes)
        $env:PGPASSFILE = $passfilePath
        Remove-Item Env:PGPASSWORD, Env:PGSERVICE, Env:PGHOSTADDR -ErrorAction SilentlyContinue
        foreach ($entry in $plan.Entries) {
            try {
                $result = Export-Database $plan $entry $archiveName
                $runLog += "$($entry.Name): $result"
            }
            catch {
                $failed = $true
                $runLog += "$($entry.Name): $($_.Exception.Message)"
            }
        }
    }
    finally {
        [IO.File]::Delete($passfilePath)
        Write-AtomicText $lastRunPath ($runLog -join [Environment]::NewLine)
    }
    if ($failed) { exit 1 }
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    if ($null -ne $runLock) {
        Write-AtomicText $lastRunPath ("$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $($_.Exception.Message)")
    }
    exit 1
}
finally {
    if ($null -ne $runLock) { $runLock.Dispose() }
}
