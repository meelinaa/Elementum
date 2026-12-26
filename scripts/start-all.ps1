# ==============================================================================
# Elementum - Startup Script (PowerShell)
# Starts: MySQL (Docker) -> API (updates the database) -> Worker
# Start the CLI yourself when the script says that everything is running.
#
# Before the first start: copy docker\.env.example to docker\.env and set the MySQL values.
# API and Worker use the same values. A local appsettings.Development.json or an existing
# ConnectionStrings__DefaultConnection variable takes precedence.
# ==============================================================================

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "  Starting Elementum                                  " -ForegroundColor Cyan
Write-Host "======================================================" -ForegroundColor Cyan

$rootDir = Split-Path -Parent $PSScriptRoot
$dockerComposeFile = Join-Path $rootDir "docker\docker-compose.yml"
$envFile = Join-Path $rootDir "docker\.env"
$apiDir = Join-Path $rootDir "src\Presentation\Elementum.Api"
$workerDir = Join-Path $rootDir "src\Presentation\Elementum.Worker"
$cliDir = Join-Path $rootDir "src\Presentation\Elementum.Cli"
$apiUrl = "http://localhost:5093"
$workerUrl = "http://localhost:5094"

# Returns the HTTP status code of a URL, or 0 if nothing answers.
function Get-StatusCode([string]$url) {
    try {
        return [int](Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 3).StatusCode
    } catch [System.Net.WebException] {
        if ($_.Exception.Response) { return [int]$_.Exception.Response.StatusCode }
        return 0
    } catch {
        return 0
    }
}

# Returns the running processes of this copy of Elementum. They lock their files, so their projects cannot be built.
function Get-ElementumProcesses([string[]]$names) {
    return @(Get-Process -Name $names -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$rootDir\*" })
}

# 1. Check configuration and Docker
Write-Host "`n[1/5] Checking configuration and Docker..." -ForegroundColor Yellow
if (-not (Test-Path $envFile)) {
    Write-Host "  [!] docker\.env is missing." -ForegroundColor Red
    Write-Host "      Copy docker\.env.example to docker\.env and set the MySQL user and passwords." -ForegroundColor Yellow
    exit 1
}
$placeholders = @(Select-String -Path $envFile -Pattern '^\s*(MYSQL_\w+)\s*=\s*<' | ForEach-Object { $_.Matches[0].Groups[1].Value })
if ($placeholders.Count -gt 0) {
    Write-Host "  [!] docker\.env still contains placeholders: $($placeholders -join ', ')" -ForegroundColor Red
    Write-Host "      Set real values before the first start. MySQL keeps the first password it was started with." -ForegroundColor Yellow
    exit 1
}
# Only the exit code counts. In Windows PowerShell, a warning of Docker would otherwise look like an error.
$ErrorActionPreference = "Continue"
docker info --format "{{.ServerVersion}}" *> $null
$dockerRunning = $LASTEXITCODE -eq 0
$ErrorActionPreference = "Stop"
if (-not $dockerRunning) {
    Write-Host "  [!] Docker Desktop is not running or not installed." -ForegroundColor Red
    Write-Host "      Please start Docker Desktop and run this script again." -ForegroundColor Yellow
    exit 1
}
Write-Host "  -> Docker is running." -ForegroundColor Green
# A second start would fail, or a Worker would run twice. An API or a Worker that does not answer still locks its files.
if ((Get-StatusCode "$apiUrl/health/live") -ne 0 -or (Get-StatusCode "$workerUrl/health") -ne 0) {
    Write-Host "  [!] Elementum seems to be running already: port 5093 or 5094 answers." -ForegroundColor Red
    Write-Host "      Stop it first with Q in the window of this script, or with scripts\stop-all.bat." -ForegroundColor Yellow
    exit 1
}
if (@(Get-ElementumProcesses "Elementum.Api", "Elementum.Worker").Count -gt 0) {
    Write-Host "  [!] The API or the Worker of Elementum is still running, although it does not answer." -ForegroundColor Red
    Write-Host "      Stop it first with scripts\stop-all.bat, and then run this script again." -ForegroundColor Yellow
    exit 1
}

# 2. Start MySQL and wait until it is healthy. Redis is optional and not needed here.
#    An open port is not enough: during its first start, MySQL is not ready yet although the port already answers.
Write-Host "`n[2/5] Starting MySQL and waiting until it is ready (first start: up to 1 minute)..." -ForegroundColor Yellow
# Older versions used another volume. Without this check, their data would seem to be lost.
$volumes = docker volume ls --quiet
if ($volumes -contains "docker_mysql_data") {
    if ($volumes -notcontains "elementum_mysql_data") {
        Write-Host "  [!] There seems to be a database of an older version (docker_mysql_data). This version uses a new one." -ForegroundColor Red
        Write-Host "      To copy its data, see `"Updating from an older version`" in docker\README.md." -ForegroundColor Yellow
        Write-Host "      To start with an empty database, run this command, and then this script again:" -ForegroundColor Yellow
        Write-Host "      docker compose -f `"$dockerComposeFile`" up -d --wait mysql" -ForegroundColor Yellow
        exit 1
    }
    Write-Host "  -> There is still a database of an older version (docker_mysql_data), which this version does not use." -ForegroundColor Gray
    Write-Host "     If you have not copied its data yet, see `"Updating from an older version`" in docker\README.md." -ForegroundColor Gray
}
docker compose -f $dockerComposeFile up -d --wait mysql
if ($LASTEXITCODE -ne 0) {
    Write-Host "  [!] MySQL did not start. Details: docker compose -f `"$dockerComposeFile`" logs mysql" -ForegroundColor Red
    Write-Host "      Is the name `"elementum-mysql`" already in use, or was the copy of an old database interrupted? Then see `"Updating from an older version`" in docker\README.md." -ForegroundColor Yellow
    exit 1
}
Write-Host "  -> MySQL is ready." -ForegroundColor Green

# Connection string for API and Worker: same database and login as in Compose, but reached from this computer.
$composeConfig = docker compose -f $dockerComposeFile config --format json | Out-String | ConvertFrom-Json
$mysqlPort = $composeConfig.services.mysql.ports[0].published
$connectionString = $composeConfig.services.api.environment.ConnectionStrings__DefaultConnection `
    -replace '^Server=mysql;Port=3306;', "Server=127.0.0.1;Port=$mysqlPort;"
$connectionString = $connectionString.Replace('$$', '$')  # "docker compose config" prints "$" as "$$"

# 3. Build everything once. If two "dotnet run" build the same projects at the same time, one of them can fail.
#    An open CLI locks its files, so it is only built when it is closed. The API and the Worker do not need it.
$cliIsOpen = @(Get-ElementumProcesses "Elementum.Cli").Count -gt 0
$projectDirs = @($apiDir, $workerDir)
if ($cliIsOpen) {
    Write-Host "`n[3/5] Building the API and the Worker (first time: up to 2 minutes)..." -ForegroundColor Yellow
} else {
    $projectDirs += $cliDir
    Write-Host "`n[3/5] Building the API, the Worker, and the CLI (first time: up to 2 minutes)..." -ForegroundColor Yellow
}
foreach ($projectDir in $projectDirs) {
    dotnet build $projectDir --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  [!] The build failed. The errors are shown above." -ForegroundColor Red
        exit 1
    }
}
Write-Host "  -> Build finished." -ForegroundColor Green
if ($cliIsOpen) {
    Write-Host "  -> The CLI is still open, so it was not built. It still shows the version from its start." -ForegroundColor Yellow
}

# Starts a project in its own window. Passes the connection string only if the project has no local settings.
# The variable is removed again, so it does not stay in the calling PowerShell session.
function Start-ElementumProject([string]$projectDir) {
    $name = "ConnectionStrings__DefaultConnection"
    $hasLocalSettings = Test-Path (Join-Path $projectDir "appsettings.Development.json")
    $passConnectionString = -not $hasLocalSettings -and -not (Test-Path "Env:$name")
    if ($passConnectionString) { Set-Item "Env:$name" $connectionString }
    try {
        return Start-Process dotnet -ArgumentList "run --no-build --project `"$projectDir`"" -WorkingDirectory $projectDir -PassThru
    } finally {
        if ($passConnectionString) { Remove-Item "Env:$name" }
    }
}

# Stops the API and the Worker, also if "dotnet run" has already ended without them.
function Stop-ElementumProjects {
    foreach ($process in $apiProcess, $workerProcess) {
        if ($process) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
    }
    Get-Process -Name "Elementum.Api", "Elementum.Worker" -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -like "$rootDir\*" } | Stop-Process -Force -ErrorAction SilentlyContinue
}

# Waits until a URL answers. Gives up if the process has ended or after the timeout.
function Wait-ForProject($process, [string]$url, [int[]]$expected, [int]$seconds) {
    for ($i = 0; $i -lt $seconds; $i++) {
        if ($process.HasExited) { return $false }
        if ($expected -contains (Get-StatusCode $url)) { return $true }
        Start-Sleep -Seconds 1
        Write-Host -NoNewline "."
    }
    return $false
}

# 4. Start Elementum.Api and Elementum.Worker. The API updates the database when it starts.
Write-Host "`n[4/5] Starting the API and the Worker in their own windows..." -ForegroundColor Yellow
$apiProcess = Start-ElementumProject $apiDir
$workerProcess = Start-ElementumProject $workerDir

Write-Host -NoNewline "  Waiting until the API can reach the database"
if (-not (Wait-ForProject $apiProcess "$apiUrl/health/ready" @(200) 120)) {
    Write-Host "`n  [!] The API did not start. To see the error, run it in a terminal:" -ForegroundColor Red
    Write-Host "      dotnet run --project `"$apiDir`"" -ForegroundColor Yellow
    Stop-ElementumProjects
    exit 1
}
Write-Host "`n  -> The API is ready." -ForegroundColor Green

# The Worker also answers with 503 if the metals API cannot be reached. It is running anyway.
Write-Host -NoNewline "  Waiting for the Worker"
if (-not (Wait-ForProject $workerProcess "$workerUrl/health" @(200, 503) 60)) {
    Write-Host "`n  [!] The Worker did not start. To see the error, run it in a terminal:" -ForegroundColor Red
    Write-Host "      dotnet run --project `"$workerDir`"" -ForegroundColor Yellow
    Stop-ElementumProjects
    exit 1
}
Write-Host "`n  -> The Worker is running." -ForegroundColor Green

# 5. Everything is running. The CLI is started separately.
Write-Host "`n======================================================" -ForegroundColor Cyan
Write-Host "  [5/5] Elementum is running.                         " -ForegroundColor Green
Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "  * API Base URL:       $apiUrl" -ForegroundColor White
Write-Host "  * API Live Prices:    $apiUrl/api/v1/prices/live" -ForegroundColor White
Write-Host "  * API Health:         $apiUrl/health/ready" -ForegroundColor White
Write-Host "  * Worker Health:      $workerUrl/health" -ForegroundColor White
Write-Host "  * API Reference:      $apiUrl/scalar/v1" -ForegroundColor White
Write-Host "  * MySQL Database:     127.0.0.1:$mysqlPort" -ForegroundColor White
Write-Host "======================================================" -ForegroundColor Cyan
if ($cliIsOpen) {
    Write-Host "`nClose the CLI that is still open, and start the current version in another terminal:" -ForegroundColor Yellow
} else {
    Write-Host "`nStart the CLI in another terminal:" -ForegroundColor Yellow
}
Write-Host "  dotnet run --project `"$cliDir`"" -ForegroundColor White
Write-Host "`nPress Q in this window to stop the API, the Worker, and MySQL. scripts\stop-all.bat stops everything, too.`n" -ForegroundColor Yellow

$warned = $false
while ($true) {
    if (-not $warned -and ($apiProcess.HasExited -or $workerProcess.HasExited)) {
        Write-Host "[!] The API or the Worker has stopped. Press Q to stop the rest, and then start this script again." -ForegroundColor Red
        $warned = $true
    }

    try {
        if ([Console]::KeyAvailable) {
            $key = [Console]::ReadKey($true)
            if ($key.Key -eq [ConsoleKey]::Q) {
                Write-Host "`nStopping services..." -ForegroundColor Yellow
                Stop-ElementumProjects
                Write-Host "Stopping Docker containers..." -ForegroundColor Yellow
                docker compose -f $dockerComposeFile stop mysql
                Write-Host "All services stopped." -ForegroundColor Green
                break
            }
        }
    } catch {
        # Fallback for non-interactive host
    }
    Start-Sleep -Milliseconds 500
}
