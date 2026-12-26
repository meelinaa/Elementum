# Samples

## demo-history.csv: synthetic prices

> [!WARNING]
> **These prices are made up.** They are not real market data. They only exist so you can try the import and see a full year in the charts of the CLI.

The file contains daily candles of gold, silver, platinum, and palladium in USD and EUR, for every weekday from 2025-12-03 to 2026-12-02 (259 days, 2,072 candles).

The metals API of the Worker only offers current prices, so a new installation starts without history. Real historical prices exist, but free sources usually do not allow passing them on. That is why this file is synthetic.

### How the prices were made

[generate-demo-history.py](generate-demo-history.py) creates the file (Python 3, no packages needed). With the same seed, it always creates the same file.

- Each metal follows a random walk with a typical daily volatility: gold 1.1 %, silver 2.0 %, platinum 1.7 %, palladium 2.1 %.
- The walk is pinned to three values: a plausible start, about the prices of 2026-08-22, and the prices of the metals API on 2026-12-03. So the charts connect to the prices that the Worker saved on these days. Every value in between is made up.
- The prices in EUR are the prices in USD, divided by a random EUR/USD rate that is pinned the same way.
- The open is close to the previous close. The high and the low lie a little outside the open and the close.

### Import

Run the Worker with the file, in the main folder of the repository. It needs the same database connection as the Worker itself (see the [Worker README](../src/Presentation/Elementum.Worker/README.md#configuration)):

```bash
dotnet run --project src/Presentation/Elementum.Worker -- --import-history "$PWD/samples/demo-history.csv"
```

`dotnet run` starts the Worker in its project folder, so the path must be complete. `"$PWD/..."` does this in Bash and PowerShell.

- Days that already have a candle keep it. Real prices are never replaced.
- The Worker README describes [the format and all checks](../src/Presentation/Elementum.Worker/README.md#importing-historical-prices).

### Remove

```bash
dotnet run --project src/Presentation/Elementum.Worker -- --remove-history "$PWD/samples/demo-history.csv"
```

This removes exactly the candles of this file. A candle with other prices stays, for example because the Worker saved it.
