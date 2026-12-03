"""Generates samples/demo-history.csv: SYNTHETIC daily candles for the demo of the history import.

The prices are made up. Each metal follows a random walk in log space that is pinned to three anchor values (a Brownian
bridge). The prices in EUR are the prices in USD divided by a random EUR/USD rate that is pinned the same way.

Usage (Python 3, no packages needed): python samples/generate-demo-history.py
The same seed always creates the same file.
"""
import datetime as dt
import math
import pathlib
import random

SEED = 20261211
OUTPUT = pathlib.Path(__file__).with_name("demo-history.csv")

START = dt.date(2025, 12, 3)
MIDDLE = dt.date(2026, 8, 21)  # The last weekday before 2026-08-22, the first day with prices of the Worker
END = dt.date(2026, 12, 2)  # The day before 2026-12-03, the day these prices were made
CLOSED = {dt.date(2025, 12, 25), dt.date(2026, 1, 1)}

# Anchors in USD: a plausible start, about the prices of 2026-08-22, and the prices of the metals API on 2026-12-03.
ANCHORS = {
    "XAU": (4180.0, 4581.8, 3736.36),
    "XAG": (56.0, 68.26, 46.1129),
    "XPT": (1640.0, 1842.3, 1368.0),
    "XPD": (1420.0, 1385.8, 981.0),
}
RATE_ANCHORS = (1.162, 1.1595, 1.0831)  # USD per EUR
DAILY_VOLATILITY = {"XAU": 0.011, "XAG": 0.020, "XPT": 0.017, "XPD": 0.021}
RATE_VOLATILITY = 0.0035

rng = random.Random(SEED)


def trading_days(first, last):
    """Weekdays without the two closed days."""
    day = first
    while day <= last:
        if day.weekday() < 5 and day not in CLOSED:
            yield day
        day += dt.timedelta(days=1)


def bridge(start, end, steps, volatility):
    """A random walk in log space with the given daily volatility, pinned to start and end. Returns steps + 1 values."""
    walk = [0.0]
    for _ in range(steps):
        walk.append(walk[-1] + rng.gauss(0.0, volatility))
    log_start, log_end = math.log(start), math.log(end)
    return [
        math.exp(walk[k] - k / steps * walk[-1] + log_start + k / steps * (log_end - log_start))
        for k in range(steps + 1)
    ]


def path(anchors, first_days, second_days, volatility):
    """One value per day: from the first to the second anchor, and from there to the third one."""
    first = bridge(anchors[0], anchors[1], len(first_days) - 1, volatility)
    second = bridge(anchors[1], anchors[2], len(second_days), volatility)
    return first + second[1:]


def main():
    first_days = list(trading_days(START, MIDDLE))
    second_days = list(trading_days(MIDDLE + dt.timedelta(days=1), END))
    days = first_days + second_days
    rates = path(RATE_ANCHORS, first_days, second_days, RATE_VOLATILITY)

    rows = []
    for symbol, anchors in ANCHORS.items():
        sigma = DAILY_VOLATILITY[symbol]
        closes = path(anchors, first_days, second_days, sigma)
        previous_close = closes[0] * math.exp(rng.gauss(0.0, sigma))
        for day, close, rate in zip(days, closes, rates):
            # The open is near the previous close. The high and low lie a little outside the open and the close.
            open_ = previous_close * math.exp(rng.gauss(0.0, 0.15 * sigma))
            high = max(open_, close) * math.exp(abs(rng.gauss(0.0, 0.5 * sigma)))
            low = min(open_, close) * math.exp(-abs(rng.gauss(0.0, 0.5 * sigma)))
            previous_close = close
            for currency, factor in (("USD", 1.0), ("EUR", 1.0 / rate)):
                o, h, l, c = (round(value * factor, 2) for value in (open_, high, low, close))
                rows.append((day, symbol, currency, o, max(h, o, c), min(l, o, c), c))

    symbols = list(ANCHORS)
    rows.sort(key=lambda row: (row[0], symbols.index(row[1]), row[2] != "USD"))
    with OUTPUT.open("w", encoding="utf-8", newline="\n") as file:
        file.write("# SYNTHETIC DEMO DATA: these are not real market prices.\n")
        file.write("# They are a random walk between plausible values, made to try the import and the charts of Elementum.\n")
        file.write("# Do not use them for any decision. samples/README.md explains how they were made.\n")
        file.write("date,symbol,currency,open,high,low,close\n")
        for day, symbol, currency, o, h, l, c in rows:
            file.write(f"{day.isoformat()},{symbol},{currency},{o:.2f},{h:.2f},{l:.2f},{c:.2f}\n")
    print(f"{OUTPUT.name}: {len(days)} days from {days[0]} to {days[-1]}, {len(rows)} candles")


if __name__ == "__main__":
    main()
