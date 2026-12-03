# Elementum.Worker

Background service of **Elementum**. It imports the prices of the metals API on a schedule, calculates the daily candles, and deletes old prices. It can also import historical daily candles from a file. [ARCHITECTURE.md](../../../ARCHITECTURE.md#importing-prices) describes each step.

---

## Operational Features

1. **Scheduled Ingestion Job (`MetalsIngestionJob`):**
   - Runs on startup and then half a second after every full hour (UTC). With an interval other than 60 minutes, it runs again after that interval.
   - Fetches the current quote and saves its prices (ticks) together with the recalculated daily candles in one transaction, with Polly v8 retries.
   - If a run fails or is skipped, the Worker tries again after 1, 2, 4, … minutes, but not later than the next scheduled run.
2. **Distributed Locking (`IDistributedLockProvider`):**
   - Prevents concurrent ingestion runs when scaled across multiple instances. A run is skipped while another instance holds the lock.
   - The lock is valid for 30 seconds and is renewed during the run. If it is lost, the run stops. If an instance crashes, another one can take over the lock after 30 seconds at the latest.
3. **Daily Maintenance:**
   - Is due on the first run after the start, and then once after every `DailyRollupHour`. Missed maintenance is caught up by the next run.
   - Recalculates the candles of all days that still have ticks. Days older than `RetentionDays` are finished: their candles are calculated for the last time, and their ticks are deleted.
   - Candles are kept permanently. Finished candles never change again, even if `RetentionDays` is increased.
4. **Safe Start:**
   - All settings are checked first, also before a single run. If one is wrong, the Worker stops before it changes the database.
   - Every run starts by applying pending EF Core migrations, until this has succeeded once. If MySQL is not ready yet, for example after restarting the computer, the run is repeated like any other failed run.
5. **Observability & Metrics (`IngestionMetrics`):**
   - Own metrics (see below), and those of .NET and the libraries. They are sent with OpenTelemetry (OTLP) if `OTEL_EXPORTER_OTLP_ENDPOINT` is set (see the [Docker README](../../../docker/README.md#monitoring)). A single run sends them at its end.
   - A warning in the log if the quote is more than two hours old, because the upstream may be frozen.
6. **Health:** `GET /health/live` (process-up, used by Compose). `GET /health` runs database and upstream checks.

| Metric | Name in Prometheus | Meaning |
|--------|--------------------|---------|
| `elementum.ingestion.runs` | `elementum_ingestion_runs_total` | Finished imports by `outcome`: `success`, `error`, or `skipped` because another instance was already importing. Failed imports include those that could not update the database or request the lock. |
| `elementum.ingestion.errors` | `elementum_ingestion_errors_total` | Failed imports by `error.type` (the type of the exception). |
| `elementum.ingestion.prices_saved` | `elementum_ingestion_prices_saved_total` | New prices. Does not increase if the upstream still sends the previous quote. |
| `elementum.ingestion.last_success.time` | `elementum_ingestion_last_success_time_seconds` | Time of the last successful import (Unix time). Does not exist before the first one. |
| `elementum.ingestion.quote.time` | `elementum_ingestion_quote_time_seconds` | Time of the prices in the last quote (Unix time). Does not change while the upstream feed is frozen. |
| `elementum.maintenance.runs` | `elementum_maintenance_runs_total` | Finished daily maintenance runs by `outcome`: `success` or `error`. |

In Prometheus, the labels are called `outcome` and `error_type`.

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

The schedule (`WorkerSchedule`) is required. A missing or invalid value stops the Worker at startup:

| Setting | Default in `appsettings.json` | Allowed values |
|---------|-------------------------------|----------------|
| `IngestionIntervalMinutes` | `60` | 1 to 1440 |
| `DailyRollupHour` (UTC) | `22` | 0 to 23 |
| `RetentionDays` | `7` | 1 to 365 |

Environment variables override these files, for example `ConnectionStrings__DefaultConnection` or `WorkerSchedule__IngestionIntervalMinutes`.

If the Worker cannot start, it writes the reason to the console, even if no logging is configured.

---

## Running the Worker

### Daemon Mode (Continuous Background Service)
```bash
dotnet run --project src/Presentation/Elementum.Worker
```

### Single Run (e.g. for cron or the Windows Task Scheduler)
```bash
dotnet run --project src/Presentation/Elementum.Worker -- --run-once
```

| Exit code | Meaning |
|-----------|---------|
| `0` | The run was successful. |
| `1` | The run failed. The log contains the error. |
| `2` | The run was skipped because another instance holds the lock. |

### Importing Historical Prices
The Worker only saves prices from the time it runs. Older daily candles can be imported from a CSV file:

```bash
dotnet run --project src/Presentation/Elementum.Worker -- --import-history "$PWD/samples/demo-history.csv"
```

`dotnet run` starts the Worker in its project folder, so a relative path would refer to that folder. `"$PWD/..."` makes it a full path in Bash and PowerShell.

The file is UTF-8, starts with a header line, and has one candle per line. Dates are UTC days, and prices use a point as decimal separator. Empty lines and lines that start with `#` are ignored:

```csv
date,symbol,currency,open,high,low,close
2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25
```

- **Checked first:** known metal (`XAU`, `XAG`, `XPT`, `XPD`), currency `USD` or `EUR`, a day before today, at most 4 decimals, plausible prices, and a low and high that fit to the open and close. Each metal, currency, and day may appear only once. If one line is wrong, the log lists the errors with their line numbers, and nothing is changed.
- **Existing candles are kept.** A day that already has a candle is skipped, so the same file can be imported again.
- **Removing:** `--remove-history <file>` removes the candles of the file again. It only removes candles with exactly the same prices, and never the candles of days with saved prices of the Worker.
- **Lock:** both commands hold the lock of the import of prices, so they never run at the same time as the import or the daily maintenance.

[samples/README.md](../../../samples/README.md) describes the demo file, which contains synthetic prices.

| Exit code | Meaning |
|-----------|---------|
| `0` | Everything was imported or removed. |
| `1` | The file contains errors or does not exist. Nothing was changed. |
| `2` | Another instance holds the lock, or the lock was lost. Run the command again: it skips what is already done. |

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
