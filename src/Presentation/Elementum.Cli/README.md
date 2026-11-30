# Elementum CLI

Terminal client for **Elementum**. It shows the current prices, trading indicators, and price charts. All data comes from the REST API (**Elementum.Api**).

---

## Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- A running **Elementum.Api** on port 5093, started with `dotnet run`, `start-all`, or Docker Compose (see the [root README](../../../README.md#getting-started))

---

## Running the CLI

From the repository root:

```bash
dotnet run --project src/Presentation/Elementum.Cli
```

---

## Configuration

No configuration is needed if the API runs on this computer on port 5093.

| Source | Description |
|--------|-------------|
| `appsettings.json` | `ApiBaseUrl`, default `http://127.0.0.1:5093/api/v1/` |
| `ELEMENTUM_API_BASEURL` | Environment variable that overrides `ApiBaseUrl` |

The default uses `127.0.0.1` because Docker Compose publishes the API only on this address. On Windows, every new connection via `localhost` would take about 2 seconds.

If the URL is missing or is not an `http(s)` URL, or if a settings file is damaged, the CLI shows a short message (`CliConfigurationException`) and exits with code 1. It also exits with code 1 if there is no keyboard because its input is redirected. In Git Bash, start it with `winpty dotnet run …`.

---

## Features & Navigation

Every view fits into a window with 80 × 30 characters.

| Menu Item | Description |
|-----------|-------------|
| **Dashboard** | Current prices of all four metals in USD and EUR, and the change in percent in the selected currency. |
| **Trading** | Open, high, low, previous close, change, daily range in percent, and a status (bullish, unchanged, or bearish) for one metal. |
| **History** | Sparkline, change in percent, and price bars for one metal (see below). |
| **Info** | Short description of the project, and the API address and log folder of this CLI. |
| **Exit** | Closes the application. |

If a value is missing, the CLI shows `n/a`. Between midnight (UTC) and the first import, for example, nobody knows the first price of the day yet.

<img src="../../../docs/screenshots/cli-main-menu.png" alt="Main menu with the entries Dashboard, Trading, History, Info and Exit" width="640" />

<img src="../../../docs/screenshots/cli-dashboard.png" alt="Prices of all four metals in USD and EUR, and their change since the start of the day" width="640" />

<img src="../../../docs/screenshots/cli-trading.png" alt="Trading analysis of gold: high, low, open, change, previous close and volatility" width="640" />

<img src="../../../docs/screenshots/cli-history.png" alt="Price chart of gold for the last 30 days, with a sparkline" width="690" />

<img src="../../../docs/screenshots/cli-info.png" alt="Information about Elementum, the address of the API and the folder of the log files" width="640" />

**History:**

| Period | Shows | Source |
|--------|-------|--------|
| **Daily** | Last price of each of the last 24 hours | Ticks |
| **Weekly** | Last price in the morning (until 11:00), at midday (until 17:00), and in the evening of 7 days, in local time | Ticks |
| **Monthly** | Close of each of the last 30 days | Daily candles |
| **Yearly** | Close of each of the last 12 months. In the current month, this is the latest saved price. | Daily candles |

The short periods end with the newest saved tick of the last 8 days. The Worker deletes ticks after 7 days by default. It keeps the daily candles, so the long periods are complete.

---

## Errors & Log Files

If a request fails, the view says why, for example that the API is not running, that its certificate is not trusted, or how long to wait. `R` tries again. Data is loaded in the background: if you leave a view while it is loading, the request is cancelled. Otherwise, it stops after 65 seconds. The API always answers before that, if necessary with an error.

Details are written to a log file, because messages on the console would end up in the middle of a view. They include the answer of the API and its correlation ID, with which you can find the request in the log of the API. The **Info** view shows the folder:

| System | Folder |
|--------|--------|
| Windows | `%LOCALAPPDATA%\Elementum\logs` |
| Linux | `~/.local/share/Elementum/logs` |
| macOS | `~/Library/Application Support/Elementum/logs` |

There is one file per day, and the newest 7 files are kept.

---

## Keyboard Controls

| Key | Action |
|-----|--------|
| `↑` / `↓` | Move the selection in the main menu |
| `Enter` / `→` | Open the selected view |
| `D` `T` `H` `I` `X` | Open the view with this key in the main menu, or exit |
| `1`–`4` | Select a metal (Trading, History) or a period (History) |
| `C` | Switch the currency between EUR and USD in a view |
| `R` | Reload the current view from the API |
| `Esc` / `←` | Go back. `Esc` in the main menu closes the CLI. |

---

## Related Documentation

- [API-Endpoints.md](../../../docs/api/API-Endpoints.md) — REST API routes and data contracts
- [docker/README.md](../../../docker/README.md) — Docker Compose deployment
