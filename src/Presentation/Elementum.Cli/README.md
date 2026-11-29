# Elementum CLI

Interactive Terminal User Interface (TUI) for **Elementum**. Shows live prices, trading indicators, and price history by querying the **Elementum.Api** REST endpoints.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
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

If the URL is missing or is not an `http(s)` URL, the CLI shows a short message (`CliConfigurationException`) and exits with code 1.

---

## Features & Navigation

| Menu Item | Description |
|-----------|-------------|
| **Dashboard** | Current prices in USD and EUR and the change in percent for all four metals. |
| **Trading** | Open, high, low, previous close, change, daily range in percent, and a bullish/bearish status for one metal. |
| **History** | Sparkline and price bars for one metal: daily, weekly, monthly, or yearly. The Worker keeps price ticks for 7 days by default, so the longer views only show these days. |
| **Info** | Short description of the project and the supported metals. |
| **Exit** | Closes the application. |

---

## Keyboard Controls

| Key | Action |
|-----|--------|
| `↑` / `↓` | Move the selection in the main menu |
| `Enter` / `→` | Open the selected view |
| `1`–`4` | Select a metal (Trading, History) or a period (History) |
| `C` | Switch the currency between EUR and USD in a view |
| `R` | Reload the current view from the API |
| `Esc` / `←` | Go back. `Esc` in the main menu closes the CLI. |

---

## Related Documentation

- [API-Endpoints.md](../../../docs/api/API-Endpoints.md) — REST API routes and data contracts
- [docker/README.md](../../../docker/README.md) — Docker Compose deployment
