[CmdletBinding()]
param(
    [ValidateSet('mechanics', 'config', 'baseline', 'performance', 'full')]
    [string]$Category = 'mechanics',
    [string]$BytesDirectory,
    [string]$Recording,
    [ValidateRange(2, 2147483647)]
    [int]$Units = 10000,
    [switch]$NoBuild,
    [switch]$ContinueOnFailure,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $PSScriptRoot 'BattleSim.csproj'
$simulator = Join-Path $PSScriptRoot 'bin/Release/net8.0/BattleSim.dll'
$started = [DateTimeOffset]::UtcNow
$runName = 'battle-verify-' + $started.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8)
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repo 'UnityProject/.codex/runs' }
$outputRoot = Join-Path $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory) $runName
[IO.Directory]::CreateDirectory($outputRoot) | Out-Null
$summaryPath = Join-Path $outputRoot 'summary.json'
$cases = [Collections.Generic.List[object]]::new()
$exitStatus = 0
$failure = $null

function Invoke-Case {
    param([string]$Name, [string[]]$Arguments)
    $log = Join-Path $outputRoot "$Name.log"
    $start = [DateTimeOffset]::UtcNow
    # Windows PowerShell converts native stderr to ErrorRecord. Preserve it and
    # use the process exit code, including when the baseline reports drift.
    $ErrorActionPreference = 'Continue'
    $output = & $dotnet @Arguments 2>&1
    $succeeded = $?
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($null -eq $code -or (-not $succeeded -and $code -eq 0)) { $code = 1 }
    if ($null -eq $output) { $output = '(no output)' }
    $output | ForEach-Object { $_.ToString() } | Set-Content -LiteralPath $log -Encoding UTF8
    $status = if ($code -eq 0) { 'passed' }
              elseif ($code -eq 3 -and $Name -in @('baseline','army-baseline')) { 'drift' }
              else { 'failed' }
    $cases.Add([ordered]@{
        name = $Name
        arguments = $Arguments
        status = $status
        exitCode = $code
        started = $start.ToString('o')
        finished = [DateTimeOffset]::UtcNow.ToString('o')
        log = $log
    })
    Write-Host "$Name $status (exit $code)"
    if ($code -eq 0) { return }
    if ($status -eq 'failed') { $script:exitStatus = 1 }
    elseif ($script:exitStatus -eq 0) { $script:exitStatus = 3 }
    Get-Content -LiteralPath $log -Tail 10 | ForEach-Object { Write-Host $_ }
    if ($Name -eq 'build' -or -not $ContinueOnFailure) { throw "Stopped at $Name. See $log" }
}

try {
    if ($Category -eq 'mechanics' -and $BytesDirectory) { throw 'Mechanics uses independent fixtures. Remove -BytesDirectory.' }
    if ($Recording -and $Category -notin @('baseline','config','full')) { throw 'Use -Recording with config, baseline or full.' }
    if ($Category -ne 'performance' -and $PSBoundParameters.ContainsKey('Units')) { throw 'Use -Units with performance.' }
    if ($Category -ne 'mechanics') {
        if (-not $BytesDirectory) { $BytesDirectory = Join-Path $repo 'UnityProject/Assets/AssetRaw/Configs/bytes' }
        if (-not (Test-Path -LiteralPath $BytesDirectory -PathType Container)) { throw "Missing bytes directory: $BytesDirectory" }
        $BytesDirectory = (Resolve-Path -LiteralPath $BytesDirectory).Path
    }
    if ($Recording) {
        if (-not (Test-Path -LiteralPath $Recording -PathType Leaf)) { throw "Missing recording: $Recording" }
        $Recording = (Resolve-Path -LiteralPath $Recording).Path
    }
    $dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop).Source
    if (-not $NoBuild) {
        Invoke-Case 'build' @('build', $project, '-c', 'Release')
    }
    if (-not (Test-Path -LiteralPath $simulator -PathType Leaf)) { throw 'Missing Release binary. Run without -NoBuild.' }

    if ($Category -in @('mechanics','full')) {
        Invoke-Case 'mechanics' @($simulator, '--mechanics')
    }
    if ($Category -in @('config','full')) {
        Invoke-Case 'config' @($simulator, '--config', $BytesDirectory)
        Invoke-Case 'matrix' @($simulator, '--matrix', $BytesDirectory)
    }
    if ($Recording) {
        Invoke-Case 'recording' @($simulator, '--replay', $Recording, $BytesDirectory)
    }
    if ($Category -in @('baseline','full')) {
        Invoke-Case 'legacy-skills' @($simulator, '--skills')
        Invoke-Case 'baseline' @($simulator, '--baseline', $BytesDirectory)
    }
    if ($Category -in @('performance','full')) {
        Invoke-Case 'wave-bench' @($simulator, '--wave-bench', $BytesDirectory)
    }
    if ($Category -in @('baseline','full')) {
        Invoke-Case 'army-baseline' @($simulator, '--army-baseline')
    }
    elseif ($Category -eq 'performance') {
        Invoke-Case 'armies' @($simulator, '--armies', "$Units")
    }
}
catch {
    $failure = $_.Exception.Message
    if ($exitStatus -eq 0) { $exitStatus = 1 }
    Write-Host $failure
}
finally {
    $status = switch ($exitStatus) { 0 { 'passed' } 3 { 'drift' } default { 'failed' } }
    $summary = [ordered]@{
        category = $Category
        status = $status
        exitCode = $exitStatus
        started = $started.ToString('o')
        finished = [DateTimeOffset]::UtcNow.ToString('o')
        repository = $repo
        simulator = $simulator
        bytesDirectory = $BytesDirectory
        recording = $Recording
        armyUnits = if ($Category -in @('baseline','full','performance')) { $Units } else { $null }
        continueOnFailure = $ContinueOnFailure.IsPresent
        noBuild = $NoBuild.IsPresent
        error = $failure
        cases = $cases
    }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $summaryPath -Encoding UTF8
    Write-Host "summary $summaryPath"
}
exit $exitStatus
