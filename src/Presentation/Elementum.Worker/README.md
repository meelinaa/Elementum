# Elementum.Worker

Background ingestion and data consolidation daemon for **Elementum**. Periodically fetches precious metal spot prices, consolidates daily price candles, and executes data retention cleanup.

---

## Operational Features

1. **Scheduled Ingestion Job (`MetalsIngestionJob`):**
   - Fetches live quotes from the external Metals API.
   - Persists price history ticks to MySQL with Polly v8 resilience retries.
2. **Distributed Locking (`IDistributedLockProvider`):**
   - Prevents concurrent ingestion runs when scaled across multiple instances.
3. **Daily Candle Consolidation & Retention:**
   - Consolidates tick history into daily OHLC summaries.
   - Cleans up raw tick data older than the configured retention period.
4. **Fail-Fast Configuration (`WorkerScheduleOptions`):**
   - Startup validation via `ValidateDataAnnotations().ValidateOnStart()`.
5. **Observability & Metrics (`IngestionMetrics`):**
   - Counters via `System.Diagnostics.Metrics` (`IngestionMetrics`). There is **no** OpenTelemetry pipeline, collector, or Prometheus scrape endpoint.
6. **Health:** `GET /health/live` (process-up, used by Compose). `GET /health` runs database and upstream checks.

---

## Configuration

`appsettings.json` is committed and contains all settings without secrets: logging, upstream URL, and schedule (`WorkerSchedule`). Only the database connection is missing. Copy `appsettings.Development.json.example` to `appsettings.Development.json` (not committed) and set the user and password:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=127.0.0.1;Port=3307;Database=Elementum-Database;User=<MYSQL_USER>;Password=<MYSQL_PASSWORD>;"
  }
}
```

Environment variables override these files, for example `ConnectionStrings__DefaultConnection` or `WorkerSchedule__IngestionIntervalMinutes`.

If the Worker cannot start, it writes the reason to the console, even if no logging is configured.

---

## Running the Worker

### Daemon Mode (Continuous Background Service)
```bash
dotnet run --project src/Presentation/Elementum.Worker
```

### Windows Service Installation (Optional)

1. **Publish:**
   ```powershell
   dotnet publish src/Presentation/Elementum.Worker/Elementum.Worker.csproj -c Release -o bin/publish
   ```
2. **Set the database connection:** Create `appsettings.Production.json` in the publish folder with the `ConnectionStrings` section shown above. A service runs in the Production environment, so it does not read `appsettings.Development.json`.
3. **Register Windows Service (as Administrator):**
   ```cmd
   sc.exe create "Elementum.Worker" binpath= "C:\path\to\publish\Elementum.Worker.exe" start= auto
   sc.exe description "Elementum.Worker" "Fetches periodic metal prices into Elementum database."
   ```
4. **Start Service:**
   ```cmd
   sc.exe start "Elementum.Worker"
   ```
