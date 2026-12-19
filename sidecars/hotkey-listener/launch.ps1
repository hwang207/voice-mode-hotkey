$ErrorActionPreference = 'Stop'

$sourceFile = Join-Path $PSScriptRoot 'VoiceHotkeySidecar.cs'
if (-not (Test-Path $sourceFile)) {
    throw "Source file not found: $sourceFile"
}

$hash = (Get-FileHash -Path $sourceFile -Algorithm SHA256).Hash.Substring(0, 12).ToLowerInvariant()

if (-not [string]::IsNullOrWhiteSpace($env:ANTIGRAVITY_EXECUTABLE_DATA_DIR)) {
    $cacheDir = Join-Path $env:ANTIGRAVITY_EXECUTABLE_DATA_DIR 'bin'
} else {
    $cacheDir = Join-Path $env:LOCALAPPDATA 'antigravity-voice-mode-hotkey\bin'
}

New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
$targetExe = Join-Path $cacheDir "voice-hotkey-sidecar-$hash.exe"

function Find-Csc {
    $candidates = @(
        "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
        "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    throw "C# compiler (csc.exe) not found under .NET Framework 4.x directories."
}

function Find-FrameworkAssembly {
    param([string]$FileName)
    $candidates = @(
        "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\$FileName",
        "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\$FileName",
        "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\WPF\$FileName",
        "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\$FileName"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    $refRoot = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework'
    if ($refRoot -and (Test-Path $refRoot)) {
        $hit = Get-ChildItem -Path $refRoot -Filter $FileName -Recurse -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    throw "Required .NET Framework assembly not found: $FileName"
}

if (-not (Test-Path $targetExe)) {
    $csc = Find-Csc
    $uiaClient = Find-FrameworkAssembly 'UIAutomationClient.dll'
    $uiaTypes  = Find-FrameworkAssembly 'UIAutomationTypes.dll'
    $winBase   = Find-FrameworkAssembly 'WindowsBase.dll'
    $tmpExe    = "$targetExe.$PID.tmp.exe"

    [Console]::Out.WriteLine("[" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + "] Compiling VoiceHotkeySidecar.cs -> $targetExe")
    [Console]::Out.Flush()

    $compileOutput = & $csc /target:winexe /optimize+ /nologo `
        /out:$tmpExe `
        /reference:System.dll `
        /reference:System.Core.dll `
        /reference:System.Windows.Forms.dll `
        /reference:$uiaClient `
        /reference:$uiaTypes `
        /reference:$winBase `
        $sourceFile 2>&1

    if ($LASTEXITCODE -ne 0) {
        if (Test-Path $tmpExe) {
            Remove-Item -Path $tmpExe -Force -ErrorAction SilentlyContinue
        }
        [Console]::Error.WriteLine(($compileOutput | Out-String).Trim())
        exit $LASTEXITCODE
    }

    try {
        Move-Item -Path $tmpExe -Destination $targetExe -Force -ErrorAction Stop
    } catch {
        if (Test-Path $tmpExe) {
            Remove-Item -Path $tmpExe -Force -ErrorAction SilentlyContinue
        }
        if (-not (Test-Path $targetExe)) {
            throw
        }
    }

    Get-ChildItem -Path $cacheDir -Filter 'voice-hotkey-sidecar-*.exe' -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -ne $targetExe } |
        ForEach-Object {
            try { Remove-Item -Path $_.FullName -Force -ErrorAction Stop } catch { }
        }
}

function Quote-Arg {
    param([string]$Arg)
    if ($null -eq $Arg -or $Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    $backslashes = 0
    foreach ($ch in $Arg.ToCharArray()) {
        if ($ch -eq '\') {
            $backslashes++
        } elseif ($ch -eq '"') {
            [void]$sb.Append('\', $backslashes * 2 + 1)
            [void]$sb.Append('"')
            $backslashes = 0
        } else {
            if ($backslashes -gt 0) {
                [void]$sb.Append('\', $backslashes)
                $backslashes = 0
            }
            [void]$sb.Append($ch)
        }
    }
    if ($backslashes -gt 0) {
        [void]$sb.Append('\', $backslashes * 2)
    }
    [void]$sb.Append('"')
    return $sb.ToString()
}

$oneShotFlags = @(
    '--probe',
    '--test-hotkey',
    '--validate-hotkey',
    '--set-hotkey',
    '--get-hotkey',
    '--reset-hotkey'
)

$childArgs = New-Object System.Collections.Generic.List[string]
$isOneShot = $false
foreach ($a in $args) {
    $s = [string]$a
    $childArgs.Add($s)
    if ($oneShotFlags -icontains $s) {
        $isOneShot = $true
    }
}

if (-not $isOneShot) {
    $childArgs.Add('--parent-pid')
    $childArgs.Add([string]$PID)
}

$argLine = ($childArgs | ForEach-Object { Quote-Arg $_ }) -join ' '

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $targetExe
$psi.Arguments = $argLine
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true

$proc = [System.Diagnostics.Process]::Start($psi)

try {
    $outTask = $proc.StandardOutput.ReadLineAsync()
    $errTask = $proc.StandardError.ReadLineAsync()

    while ($null -ne $outTask -or $null -ne $errTask) {
        $pending = New-Object System.Collections.Generic.List[System.Threading.Tasks.Task]
        if ($null -ne $outTask) { $pending.Add($outTask) }
        if ($null -ne $errTask) { $pending.Add($errTask) }

        if ($pending.Count -gt 0) {
            [void][System.Threading.Tasks.Task]::WaitAny($pending.ToArray(), 500)
        }

        if ($null -ne $outTask -and $outTask.IsCompleted) {
            $line = $outTask.GetAwaiter().GetResult()
            if ($null -eq $line) {
                $outTask = $null
            } else {
                [Console]::Out.WriteLine($line)
                [Console]::Out.Flush()
                $outTask = $proc.StandardOutput.ReadLineAsync()
            }
        }

        if ($null -ne $errTask -and $errTask.IsCompleted) {
            $line = $errTask.GetAwaiter().GetResult()
            if ($null -eq $line) {
                $errTask = $null
            } else {
                [Console]::Error.WriteLine($line)
                [Console]::Error.Flush()
                $errTask = $proc.StandardError.ReadLineAsync()
            }
        }

        if ($proc.HasExited -and $null -eq $outTask -and $null -eq $errTask) {
            break
        }
    }

    $proc.WaitForExit()
    exit $proc.ExitCode
} finally {
    if ($null -ne $proc) {
        $proc.Dispose()
    }
}
