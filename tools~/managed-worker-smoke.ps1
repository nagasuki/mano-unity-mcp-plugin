param(
    [string]$EditorPath = 'C:\Program Files\Unity\Hub\Editor\6000.6.0f1\Editor\Unity.exe',
    [string]$ProjectPath = 'D:\ManoUnityMCP\.work\phase3-managed-worker-fixture',
    [int]$ColdLaunches = 1,
    [int]$StartupTimeoutSec = 300,
    [string]$ReportPath = 'D:\ManoUnityMCP\.work\phase3-worker-smoke.json'
)
$ErrorActionPreference = 'Stop'
$pluginRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$workerDir = Join-Path $env:LOCALAPPDATA 'ManoStudio\ManoUnityMCP\workers'
New-Item -ItemType Directory -Force -Path $workerDir | Out-Null
$projectRoot = [System.IO.Path]::GetFullPath($ProjectPath)
$assets = Join-Path $projectRoot 'Assets'
$packages = Join-Path $projectRoot 'Packages'
$settings = Join-Path $projectRoot 'ProjectSettings'

function Write-FixtureManifest {
    if (!(Test-Path $assets) -or !(Test-Path $settings)) {
        New-Item -ItemType Directory -Force -Path $assets, $packages, $settings | Out-Null
        $pluginPosix = $pluginRoot.Replace('\', '/')
        $manifest = @{ dependencies = @{ 'com.anklebreaker.unity-mcp' = "file:$pluginPosix" } } | ConvertTo-Json
        [System.IO.File]::WriteAllText((Join-Path $packages 'manifest.json'), $manifest)
    }
}

function Invoke-Http {
    param(
        [string]$Uri,
        [string]$Method = 'GET',
        [hashtable]$Headers = @{},
        [string]$Body,
        [string]$ContentType = 'application/json'
    )
    $params = @{
        Uri = $Uri
        Method = $Method
        Headers = $Headers
        SkipHttpErrorCheck = $true
        TimeoutSec = 15
    }
    if ($null -ne $Body) {
        $params.Body = $Body
        $params.ContentType = $ContentType
    }
    return Invoke-WebRequest @params
}

function Submit-Command {
    param([int]$Port, [string]$Token, [string]$Agent, [string]$Route, [hashtable]$Params = @{})
    $tokenHeaders = @{ 'X-Mano-Worker-Token' = $Token }
    $null = Invoke-Http -Uri "http://127.0.0.1:$Port/api/queue/info" -Headers $tokenHeaders
    $bodyText = ($Params | ConvertTo-Json -Compress -Depth 20)
    if ($null -eq $bodyText -or $bodyText -eq '') { $bodyText = '{}' }
    $payload = @{
        apiPath = $Route
        method = 'POST'
        body = $bodyText
        agentId = $Agent
    } | ConvertTo-Json -Compress -Depth 10
    $submit = Invoke-Http -Uri "http://127.0.0.1:$Port/api/queue/submit" -Method POST -Headers $tokenHeaders -Body $payload
    if ($submit.StatusCode -ne 202) { throw "queue/submit $Route failed: HTTP $($submit.StatusCode) $($submit.Content)" }
    $ticket = $submit.Content | ConvertFrom-Json
    $ticketId = $ticket.ticketId
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        $statusResponse = Invoke-Http -Uri "http://127.0.0.1:$Port/api/queue/status?ticketId=$ticketId" -Headers $tokenHeaders
        if ($statusResponse.StatusCode -eq 200) {
            $ticketState = $statusResponse.Content | ConvertFrom-Json
            if ($ticketState.status -eq 'Completed') { return $ticketState.result }
            if ($ticketState.status -eq 'Failed' -or $ticketState.status -eq 'TimedOut') {
                throw "command $Route failed: $($ticketState.status) $($ticketState.errorMessage)"
            }
        } elseif ($statusResponse.StatusCode -ne 404) {
            throw "queue/status $Route failed: HTTP $($statusResponse.StatusCode) $($statusResponse.Content)"
        }
        Start-Sleep -Milliseconds 100
    }
    throw "command $Route timed out waiting for queue ticket $ticketId"
}

function Wait-RegistryEntry {
    param([int]$ProcessId, [string]$Project, [int]$TimeoutSec)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $registryPath = Join-Path $env:LOCALAPPDATA 'UnityMCP\instances.json'
    while ((Get-Date) -lt $deadline) {
        if (Test-Path $registryPath) {
            try {
                $entries = Get-Content $registryPath -Raw | ConvertFrom-Json
                foreach ($entry in @($entries)) {
                    if ([int64]$entry.processId -eq $ProcessId -and $entry.managed -eq $true -and
                        ([System.IO.Path]::GetFullPath($entry.projectPath).TrimEnd('\','/') -ieq $Project.TrimEnd('\','/'))) {
                        return $entry
                    }
                }
            } catch { }
        }
        if (!(Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { return $null }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

function Test-ManagedWorker {
    param([int]$Generation)
    $runId = [guid]::NewGuid().ToString('N')
    $manifestPath = Join-Path $workerDir "worker-$runId.json"
    $nonce = (([guid]::NewGuid().ToString('N')) + ([guid]::NewGuid().ToString('N')))
    $logPath = Join-Path 'D:\ManoUnityMCP\.work' "phase3-worker-$runId.log"
    $arguments = @(
        '-batchmode',
        '-projectPath', $projectRoot,
        '-manoWorkerManifest', $manifestPath,
        '-logFile', $logPath
    )
    $process = Start-Process -FilePath $EditorPath -ArgumentList $arguments -PassThru -WindowStyle Hidden
    $now = (Get-Date).ToUniversalTime()
    $manifestObject = @{
        schemaVersion = 1
        role = 'managed-worker'
        generation = $Generation
        pid = $process.Id
        processStartTimeUtc = $process.StartTime.ToUniversalTime().ToString('o')
        projectPath = $projectRoot
        projectName = [System.IO.Path]::GetFileName($projectRoot)
        unityVersion = '6000.6.0f1'
        unityExecutable = [System.IO.Path]::GetFullPath($EditorPath)
        mode = 'batch-gpu'
        preferredPort = 0
        nonce = $nonce
        createdAtUtc = $now.ToString('o')
        expiresAtUtc = $now.AddSeconds(600).ToString('o')
    } | ConvertTo-Json -Depth 6
    $tempManifest = "$manifestPath.tmp"
    [System.IO.File]::WriteAllText($tempManifest, $manifestObject)
    Move-Item -Force -LiteralPath $tempManifest -Destination $manifestPath

    try {
        $entry = Wait-RegistryEntry -ProcessId $process.Id -Project $projectRoot -TimeoutSec $StartupTimeoutSec
        if ($null -eq $entry) {
            $tail = if (Test-Path $logPath) { (Get-Content $logPath -Tail 20) -join "`n" } else { 'no log' }
            throw "managed worker did not register within $StartupTimeoutSec seconds. Log tail:`n$tail"
        }
        $port = [int]$entry.port
        $base = "http://127.0.0.1:$port"
        $auth = @{ 'X-Mano-Worker-Token' = $nonce }

        $unauthorized = Invoke-Http -Uri "$base/api/ping"
        if ($unauthorized.StatusCode -ne 401) { throw "unauthenticated ping returned $($unauthorized.StatusCode), expected 401" }
        $authorized = Invoke-Http -Uri "$base/api/ping" -Headers $auth
        if ($authorized.StatusCode -ne 200) { throw "authenticated ping returned $($authorized.StatusCode)" }
        $ping = $authorized.Content | ConvertFrom-Json
        if ([int64]$ping.processId -ne $process.Id) { throw 'ping processId does not match the spawned worker' }
        $infoResponse = Invoke-Http -Uri "$base/api/mano/worker-info" -Headers $auth
        if ($infoResponse.StatusCode -ne 200) { throw "worker-info returned $($infoResponse.StatusCode)" }
        $info = $infoResponse.Content | ConvertFrom-Json
        if ($info.role -ne 'managed-worker' -or $info.generation -ne $Generation -or $info.mode -ne 'batch-gpu') {
            throw "worker-info mismatch: $($infoResponse.Content)"
        }
        $infoUnauthorized = Invoke-Http -Uri "$base/api/mano/worker-info"
        if ($infoUnauthorized.StatusCode -ne 401) { throw "unauthenticated worker-info returned $($infoUnauthorized.StatusCode)" }
        $badOrigin = Invoke-Http -Uri "$base/api/ping" -Headers @{ 'X-Mano-Worker-Token' = $nonce; 'Origin' = 'http://evil.example' }
        if ($badOrigin.StatusCode -ne 403) { throw "cross-origin ping returned $($badOrigin.StatusCode), expected 403" }
        $queueUnauthorized = Invoke-Http -Uri "$base/api/queue/submit" -Method POST -Headers @{ 'Origin' = 'http://127.0.0.1' } -Body '{}'
        if ($queueUnauthorized.StatusCode -ne 401) { throw "unauthenticated queue submit returned $($queueUnauthorized.StatusCode)" }

        $agent = "phase3-smoke-$runId"
        $state = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'editor/state'
        if ($null -eq $state) { throw 'editor/state returned null' }
        $newScene = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'scene/new' -Params @{ discardUnsavedChanges = $true }
        $created = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'gameobject/create' -Params @{
            name = 'ManoWorkerCube'; primitiveType = 'Cube'
        }
        $moved = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'gameobject/set-transform' -Params @{
            path = 'ManoWorkerCube'; position = @{ x = 3; y = 0; z = 0 }
        }
        $saved = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'scene/save' -Params @{
            path = 'Assets/ManoWorkerScene.unity'; overwrite = $true
        }
        $newAgain = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'scene/new' -Params @{ discardUnsavedChanges = $true }
        $opened = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'scene/open' -Params @{
            path = 'Assets/ManoWorkerScene.unity'; discardUnsavedChanges = $true
        }
        $hierarchy = Submit-Command -Port $port -Token $nonce -Agent $agent -Route 'scene/hierarchy' -Params @{}
        $hierarchyText = $hierarchy | ConvertTo-Json -Depth 30 -Compress
        $sceneFile = Join-Path $projectRoot 'Assets/ManoWorkerScene.unity'
        if (!(Test-Path $sceneFile)) { throw 'scene file was not created on disk' }
        if ($hierarchyText -notmatch 'ManoWorkerCube') { throw 'reopened scene hierarchy does not contain ManoWorkerCube' }

        return [ordered]@{
            generation = $Generation
            pid = $process.Id
            port = $port
            unauthorizedPingStatus = $unauthorized.StatusCode
            authorizedPingStatus = $authorized.StatusCode
            crossOriginStatus = $badOrigin.StatusCode
            unauthenticatedQueueSubmitStatus = $queueUnauthorized.StatusCode
            workerInfo = [ordered]@{
                role = $info.role; generation = $info.generation; mode = $info.mode
                workerId = $info.workerId; projectPath = $info.projectPath
                processId = $info.processId; unityVersion = $info.unityVersion
                protocolVersion = $info.protocolVersion
            }
            editorState = [ordered]@{
                isPlaying = $state.isPlaying; isCompiling = $state.isCompiling
                unityVersion = $state.unityVersion; projectPath = $state.projectPath
            }
            sceneCreate = $created
            sceneMove = $moved
            sceneSave = $saved
            sceneOpen = $opened
            hierarchyContainsCube = ($hierarchyText -match 'ManoWorkerCube')
            sceneFileExists = (Test-Path $sceneFile)
            registryManaged = $entry.managed
            registryGeneration = $entry.workerGeneration
        }
    } finally {
        try {
            if ($process -and !$process.HasExited) {
                # Disposable fixture; forced cleanup is explicit in the test harness only.
                $process.Kill($true)
                $process.WaitForExit(10000) | Out-Null
            }
        } catch { }
        Remove-Item -Force -LiteralPath $manifestPath -ErrorAction SilentlyContinue
    }
}

function Test-NormalBatchExclusion {
    $logPath = Join-Path 'D:\ManoUnityMCP\.work' ("phase3-normal-batch-" + [guid]::NewGuid().ToString('N') + '.log')
    $registryPath = Join-Path $env:LOCALAPPDATA 'UnityMCP\instances.json'
    $before = @()
    if (Test-Path $registryPath) {
        try { $before = @(Get-Content $registryPath -Raw | ConvertFrom-Json) } catch { }
    }
    $arguments = @('-batchmode', '-nographics', '-quit', '-projectPath', $projectRoot, '-logFile', $logPath)
    $process = Start-Process -FilePath $EditorPath -ArgumentList $arguments -PassThru -WindowStyle Hidden
    if (!$process.WaitForExit(300000)) { $process.Kill($true); throw 'normal batch Unity run did not exit' }
    $log = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { '' }
    $serverStarted = $log -match '\[AB-UMCP\] Server started'
    $workerActivated = $log -match '\[Mano Worker\] Claimed managed worker role'
    $after = @()
    if (Test-Path $registryPath) {
        try { $after = @(Get-Content $registryPath -Raw | ConvertFrom-Json) } catch { }
    }
    $newEntry = $after | Where-Object {
        $_.processId -eq $process.Id -and ([System.IO.Path]::GetFullPath($_.projectPath).TrimEnd('\','/') -ieq $projectRoot.TrimEnd('\','/'))
    }
    return [ordered]@{
        exitCode = $process.ExitCode
        serverStarted = $serverStarted
        workerActivated = $workerActivated
        newRegistryEntry = [bool]$newEntry
        passed = (-not $serverStarted) -and (-not $workerActivated) -and (-not $newEntry)
    }
}

Write-FixtureManifest
$results = @()
for ($i = 1; $i -le $ColdLaunches; $i++) {
    Write-Output "Managed worker cold launch $i/$ColdLaunches..."
    $results += Test-ManagedWorker -Generation $i
    Write-Output "  OK pid=$($results[-1].pid) port=$($results[-1].port) auth=$($results[-1].unauthorizedPingStatus)/$($results[-1].authorizedPingStatus) scene=$($results[-1].sceneFileExists)"
}
Write-Output "Normal CI/batch exclusion run..."
$exclusion = Test-NormalBatchExclusion
if (-not $exclusion.passed) { throw "normal batch exclusion failed: $($exclusion | ConvertTo-Json -Compress)" }
$report = [ordered]@{
    schemaVersion = 1
    phase = 3
    editor = '6000.6.0f1'
    mode = 'batch-gpu'
    coldLaunches = $ColdLaunches
    workers = $results
    normalBatchExclusion = $exclusion
}
New-Item -ItemType Directory -Force -Path (Split-Path $ReportPath -Parent) | Out-Null
$report | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
Write-Output "Smoke passed. Report: $ReportPath"
