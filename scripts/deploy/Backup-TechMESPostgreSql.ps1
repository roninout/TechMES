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

function Test-NetworkToolsFolder([string]$Folder) {
    if ($Folder.StartsWith('\\')) { return $true }
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($Folder))
    return $drive.DriveType -eq [IO.DriveType]::Network
}

function Get-ContentKey([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return [BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($Text))).Replace('-', '')
    }
    finally {
        $sha.Dispose()
    }
}

function Copy-PostgreSqlClientLocally([string]$Folder) {
    $executables = @('pg_dump.exe', 'pg_restore.exe')
    $paths = @($executables | ForEach-Object { Join-Path $Folder $_ })
    $paths += @([IO.Directory]::EnumerateFiles($Folder) | Where-Object {
        [IO.Path]::GetExtension($_) -in @('.dll', '.manifest')
    })
    $files = @(Get-FileHash -LiteralPath ($paths | Sort-Object) -Algorithm SHA256)
    $manifest = ($files | ForEach-Object { "$([IO.Path]::GetFileName($_.Path)) $($_.Hash)" }) -join [Environment]::NewLine

    # Published client copies are immutable, so a running task can finish with its original files.
    $destination = Join-Path $PSScriptRoot ("pg-client-" + (Get-ContentKey $manifest))
    if ([IO.Directory]::Exists($destination)) {
        foreach ($exe in $executables) {
            Invoke-PgTool (Join-Path $destination $exe) @('--version')
        }
        return $destination
    }

    $incoming = Join-Path $PSScriptRoot ("pg-client-incoming-" + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($incoming) | Out-Null
    try {
        foreach ($file in $files) {
            $target = Join-Path $incoming ([IO.Path]::GetFileName($file.Path))
            [IO.File]::Copy($file.Path, $target)
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $file.Hash) {
                throw "PostgreSQL client file changed during copying: $($file.Path)"
            }
        }
        foreach ($exe in $executables) {
            Invoke-PgTool (Join-Path $incoming $exe) @('--version')
        }
        [IO.Directory]::Move($incoming, $destination)
    }
    finally {
        if ([IO.Directory]::Exists($incoming)) { [IO.Directory]::Delete($incoming, $true) }
    }

    return $destination
}

function Register-MonthlyBackupTask([datetime]$StartAt, [bool]$Enabled, [string]$Executable, [string]$Arguments) {
    $scheduler = New-Object -ComObject 'Schedule.Service'
    $scheduler.Connect()
    $task = $scheduler.NewTask(0)
    $task.RegistrationInfo.Description = 'PostgreSQL TAR archives for TechMES'
    $task.Settings.StartWhenAvailable = $true
    $task.Settings.MultipleInstances = 2 # TASK_INSTANCES_IGNORE_NEW
    $task.Settings.Enabled = $Enabled

    $trigger = $task.Triggers.Create(4) # TASK_TRIGGER_MONTHLY
    $trigger.StartBoundary = $StartAt.ToString("yyyy-MM-dd'T'HH:mm:ss", [Globalization.CultureInfo]::InvariantCulture)
    $trigger.DaysOfMonth = 1 # Bit 0 selects the first day.
    $trigger.MonthsOfYear = 0x0FFF
    $trigger.Enabled = $true

    $action = $task.Actions.Create(0) # TASK_ACTION_EXEC
    $action.Path = $Executable
    $action.Arguments = $Arguments
    $action.WorkingDirectory = $PSScriptRoot

    $root = $scheduler.GetFolder('\')
    # TASK_CREATE_OR_UPDATE and TASK_LOGON_SERVICE_ACCOUNT.
    $root.RegisterTaskDefinition($taskName, $task, 6, 'SYSTEM', $null, 5, $null) | Out-Null
}

function Register-BackupTask([string]$Frequency, [datetime]$StartAt, [bool]$Enabled) {
    $powerShellPath = Join-Path $PSHOME 'powershell.exe'
    $scriptPath = Join-Path $PSScriptRoot 'Backup-TechMESPostgreSql.ps1'
    $arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $scriptPath + '"'

    # ScheduledTasks cmdlets expose daily and weekly triggers. Use the scheduler API for monthly.
    if ($Frequency -eq 'Monthly') {
        Register-MonthlyBackupTask $StartAt $Enabled $powerShellPath $arguments
        return
    }

    $action = New-ScheduledTaskAction -Execute $powerShellPath -Argument $arguments -WorkingDirectory $PSScriptRoot
    $trigger = if ($Frequency -eq 'Weekly') {
        New-ScheduledTaskTrigger -Weekly -WeeksInterval 1 -DaysOfWeek Monday -At $StartAt
    }
    else {
        New-ScheduledTaskTrigger -Daily -At $StartAt
    }
    $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -Disable:(-not $Enabled)
    $registration = @{
        TaskName = $taskName
        Action = $action
        Trigger = $trigger
        Principal = $principal
        Settings = $settings
        Description = 'PostgreSQL TAR archives for TechMES'
    }
    Register-ScheduledTask @registration -Force | Out-Null
}

function Set-BackupTask {
    $plan = Read-PlanInput
    $frequency = if ($plan.Frequency) { $plan.Frequency } else { 'Daily' }
    if ($frequency -notin @('Daily', 'Weekly', 'Monthly')) {
        throw "Invalid backup frequency: '$frequency'."
    }
    $clock = [datetime]::ParseExact($plan.Time, 'HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    $startAt = [datetime]::Today.Add($clock.TimeOfDay)

    if ($plan.Enabled -and (Test-NetworkToolsFolder $plan.Binaries)) {
        try {
            $localTools = Copy-PostgreSqlClientLocally $plan.Binaries
            $plan | Add-Member -NotePropertyName ScheduledBinaries -NotePropertyValue $localTools
        }
        catch {
            throw "Could not prepare a local PostgreSQL client from $($plan.Binaries): $($_.Exception.Message)"
        }
    }

    # LocalMachine allows SYSTEM to decrypt credentials supplied by an administrator.
    # Access to both the encrypted plan and temporary pgpass file is restricted by the directory ACL.
    $passfileBytes = $utf8.GetBytes($plan.Passfile + [Environment]::NewLine)
    $encrypted = [Security.Cryptography.ProtectedData]::Protect(
        $passfileBytes, $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
    $plan.Passfile = [Convert]::ToBase64String($encrypted)

    $previousPlan = if ([IO.File]::Exists($planPath)) { [IO.File]::ReadAllText($planPath) }
    Write-AtomicText $planPath ($plan | ConvertTo-Json -Depth 8)
    try {
        Register-BackupTask $frequency $startAt $plan.Enabled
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
    $global:LASTEXITCODE = $null
    try {
        $messages = @(& $Tool @Arguments 2>&1)
    }
    catch {
        throw "Cannot start '$Tool': $($_.Exception.Message)"
    }
    if ($null -eq $global:LASTEXITCODE) {
        throw "Cannot start '$Tool': $(($messages | ForEach-Object { "$_" }) -join ' ')"
    }
    if ($global:LASTEXITCODE -ne 0) {
        $detail = ($messages | ForEach-Object { "$_" }) -join ' '
        throw "$(Split-Path $Tool -Leaf) ($global:LASTEXITCODE): $detail"
    }
}

function Get-ArchivePath($Plan, $Entry, [string]$Directory, [datetime]$Started) {
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $day = $Started.ToString('yyyy-MM-dd', $culture)

    if (-not $Entry.ArchivePrefix) {
        # A scheduled plan saved before this update can still run until it is saved again.
        $stamp = if ($Manual) { $Started.ToString('yyyy-MM-dd_HH-mm-ss-fff', $culture) } else { $day }
        $legacyPath = Join-Path $Directory ($stamp + '.tar')
        if (-not [IO.File]::Exists($legacyPath)) { return $legacyPath }
        return
    }

    $directoryKey = [IO.Path]::GetFullPath($Directory).TrimEnd([char[]]'\/').ToUpperInvariant()
    $receipt = Join-Path $PSScriptRoot ('daily-' + (Get-ContentKey ($directoryKey + '|' + $Entry.Name)) + '.txt')
    $reservedName = if ([IO.File]::Exists($receipt)) { [IO.File]::ReadAllText($receipt) } else { '' }
    $datePrefix = "$($Entry.ArchivePrefix)_$day"

    if (-not $Manual) {
        if ($reservedName.StartsWith($datePrefix + '_', [StringComparison]::Ordinal) -and
            [IO.Path]::GetFileName($reservedName) -ceq $reservedName -and
            [IO.File]::Exists((Join-Path $Directory $reservedName))) {
            return
        }

        $legacyDirectory = Join-Path $Plan.Folder $Entry.LegacyDirectory
        if ([IO.File]::Exists((Join-Path $legacyDirectory ($day + '.tar'))) -or
            [IO.File]::Exists((Join-Path $Directory ($day + '.tar'))) -or
            [IO.File]::Exists((Join-Path $Directory ($datePrefix + '.tar')))) {
            return
        }
    }

    $stem = $datePrefix + '_' + $Started.ToString('HH-mm-ss', $culture)
    $name = $stem + '.tar'
    $sequence = 2
    while ([IO.File]::Exists((Join-Path $Directory $name)) -or ($Manual -and $name -eq $reservedName)) {
        $name = $stem + '_' + $sequence.ToString($culture) + '.tar'
        $sequence++
    }

    # Reserve the scheduled name before creating the file. A retry checks that the archive exists.
    if (-not $Manual) { Write-AtomicText $receipt $name }
    return (Join-Path $Directory $name)
}

function Export-Database($Plan, $Entry, [datetime]$Started) {
    $targetDirectory = Join-Path $Plan.Folder $Entry.Directory
    $archivePath = Get-ArchivePath $Plan $Entry $targetDirectory $Started
    if (-not $archivePath) { return 'archive already exists' }

    try {
        [IO.Directory]::CreateDirectory($targetDirectory) | Out-Null
        $probePath = Join-Path $targetDirectory ('.' + [guid]::NewGuid().ToString('N') + '.tmp')
        $probe = [IO.FileStream]::new($probePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write,
            [IO.FileShare]::None, 1, [IO.FileOptions]::DeleteOnClose)
        $probe.Dispose()
    }
    catch {
        throw "Cannot write to archive folder '$targetDirectory': $($_.Exception.Message)"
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
                return "saved $([IO.Path]::GetFileName($archivePath)) from $($endpoint.Host):$($endpoint.Port)"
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
$mode = if ($Manual) { 'manual' } else { 'scheduled' }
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
        if ($plan.ScheduledBinaries) {
            $plan.Binaries = $plan.ScheduledBinaries
        }
        $key = [Convert]::FromBase64String($plan.Passfile)
        $passfileBytes = [Security.Cryptography.ProtectedData]::Unprotect(
            $key, $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
    }
    foreach ($exe in @('pg_dump.exe', 'pg_restore.exe')) {
        Invoke-PgTool (Join-Path $plan.Binaries $exe) @('--version')
    }
    $passfilePath = Join-Path $PSScriptRoot ([guid]::NewGuid().ToString('N') + '.pgpass')
    $started = Get-Date
    $runLog = @("$($started.ToString('yyyy-MM-dd HH:mm:ss')) ($mode)", "Tools: $($plan.Binaries)")
    $failed = $false
    try {
        [IO.File]::WriteAllBytes($passfilePath, $passfileBytes)
        $env:PGPASSFILE = $passfilePath
        Remove-Item Env:PGPASSWORD, Env:PGSERVICE, Env:PGHOSTADDR -ErrorAction SilentlyContinue
        foreach ($entry in $plan.Entries) {
            try {
                $result = Export-Database $plan $entry $started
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
        Write-AtomicText $lastRunPath ("$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ($mode) $($_.Exception.Message)")
    }
    exit 1
}
finally {
    if ($null -ne $runLock) { $runLock.Dispose() }
}
