# ==============================================================================
# Elementum - All-in-One Startup Script (PowerShell)
# Starts: MySQL (Docker) -> Database Auto-Migration -> API -> Worker -> CLI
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

# 1. Check configuration and Docker
Write-Host "`n[1/4] Checking configuration and Docker..." -ForegroundColor Yellow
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
try {
    $dockerInfo = docker info 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Docker is not running."
    }
    Write-Host "  -> Docker is running." -ForegroundColor Green
} catch {
    Write-Host "  [!] Docker Desktop is not running or not installed." -ForegroundColor Red
    Write-Host "      Please start Docker Desktop and run this script again." -ForegroundColor Yellow
    exit 1
}

# 2. Start MySQL and wait until it is healthy. Redis is optional and not needed here.
#    An open port is not enough: during its first start, MySQL is not ready yet although the port already answers.
Write-Host "`n[2/4] Starting MySQL and waiting until it is ready (first start: up to 1 minute)..." -ForegroundColor Yellow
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

# Starts a project in its own window. Passes the connection string only if the project has no local settings.
# The variable is removed again, so it does not stay in the calling PowerShell session.
function Start-ElementumProject([string]$projectDir) {
    $name = "ConnectionStrings__DefaultConnection"
    $hasLocalSettings = Test-Path (Join-Path $projectDir "appsettings.Development.json")
    $passConnectionString = -not $hasLocalSettings -and -not (Test-Path "Env:$name")
    if ($passConnectionString) { Set-Item "Env:$name" $connectionString }
    try {
        return Start-Process dotnet -ArgumentList "run --project `"$projectDir`"" -WorkingDirectory $projectDir -PassThru
    } finally {
        if ($passConnectionString) { Remove-Item "Env:$name" }
    }
}

# 3. Start Elementum.Api and Elementum.Worker
Write-Host "`n[3/4] Launching Elementum.Api and Elementum.Worker..." -ForegroundColor Yellow

$apiDir = Join-Path $rootDir "src\Presentation\Elementum.Api"
$workerDir = Join-Path $rootDir "src\Presentation\Elementum.Worker"
$cliDir = Join-Path $rootDir "src\Presentation\Elementum.Cli"

# Start API in separate process window
$apiProcess = Start-ElementumProject $apiDir
Write-Host "  -> Elementum.Api starting (PID: $($apiProcess.Id))..." -ForegroundColor Green

# Start Worker in separate process window
$workerProcess = Start-ElementumProject $workerDir
Write-Host "  -> Elementum.Worker starting (PID: $($workerProcess.Id))..." -ForegroundColor Green

# Wait for API to become reachable on port 5093
Write-Host "`nWaiting for API (http://localhost:5093) to complete startup..." -ForegroundColor Yellow
$apiReady = $false
$apiRetries = 0
while ($apiRetries -lt 30) {
    $apiRetries++
    try {
        $tcpClient = New-Object System.Net.Sockets.TcpClient
        $asyncResult = $tcpClient.BeginConnect("127.0.0.1", 5093, $null, $null)
        $success = $asyncResult.AsyncWaitHandle.WaitOne(1000, $false)
        if ($success -and $tcpClient.Connected) {
            $tcpClient.EndConnect($asyncResult)
            $tcpClient.Close()
            $apiReady = $true
            break
        }
        $tcpClient.Close()
    } catch { }
    Start-Sleep -Seconds 1
    Write-Host -NoNewline "."
}

if ($apiReady) {
    Write-Host "`n  -> API is online and listening on http://localhost:5093" -ForegroundColor Green
} else {
    Write-Host "`n  [!] Note: API startup taking longer than expected. Check the API console window for logs." -ForegroundColor Yellow
}

# 4. Start Elementum.Cli
Write-Host "`n[4/4] Launching Elementum.Cli Terminal Dashboard..." -ForegroundColor Yellow
$cliProcess = Start-Process dotnet -ArgumentList "run --project `"$cliDir`"" -WorkingDirectory $cliDir -PassThru
Write-Host "  -> Elementum.Cli started (PID: $($cliProcess.Id))" -ForegroundColor Green

Write-Host "`n======================================================" -ForegroundColor Cyan
Write-Host "  All services are running!                           " -ForegroundColor Green
Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "  * CLI Terminal:       Running in separate window" -ForegroundColor White
Write-Host "  * API Base URL:       http://localhost:5093" -ForegroundColor White
Write-Host "  * API Live Prices:    http://localhost:5093/api/v1/prices/live" -ForegroundColor White
Write-Host "  * API Health:         http://localhost:5093/health/live" -ForegroundColor White
Write-Host "  * Worker Health:      http://localhost:5094/health" -ForegroundColor White
Write-Host "  * API Reference:      http://localhost:5093/scalar/v1" -ForegroundColor White
Write-Host "  * MySQL Database:     127.0.0.1:$mysqlPort" -ForegroundColor White
Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "`nAuto-migrations & master data seeding are executed automatically on startup." -ForegroundColor Gray
Write-Host "`nClosing the CLI window or pressing 'Q' in this window will stop all services.`n" -ForegroundColor Yellow

while ($true) {
    # Check if CLI window was closed
    if ($cliProcess.HasExited) {
        Write-Host "`nCLI was closed. Stopping backend services..." -ForegroundColor Yellow
        try { Stop-Process -Id $apiProcess.Id -Force -ErrorAction SilentlyContinue } catch {}
        try { Stop-Process -Id $workerProcess.Id -Force -ErrorAction SilentlyContinue } catch {}
        Write-Host "Stopping Docker containers..." -ForegroundColor Yellow
        docker compose -f $dockerComposeFile stop mysql
        Write-Host "All services stopped." -ForegroundColor Green
        break
    }

    try {
        if ([Console]::KeyAvailable) {
            $key = [Console]::ReadKey($true)
            if ($key.Key -eq [ConsoleKey]::Q) {
                Write-Host "`nStopping services..." -ForegroundColor Yellow
                try { Stop-Process -Id $apiProcess.Id -Force -ErrorAction SilentlyContinue } catch {}
                try { Stop-Process -Id $workerProcess.Id -Force -ErrorAction SilentlyContinue } catch {}
                try { Stop-Process -Id $cliProcess.Id -Force -ErrorAction SilentlyContinue } catch {}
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
