# 4. Always calculate candles from all ticks of the day

**Status:** accepted

## Context

Each daily candle (open, high, low, close) used to be updated with every new price, based on its previous values. This was fast, but the result depended on the order of the prices and on how often they were saved. Two errors were possible:

- If a price was corrected, the high or low of the candle kept the wrong value.
- If two processes saved prices at the same time, one of the changes could get lost.

## Decision

Every save recalculates the candles of the affected days from **all** ticks of these days, in the same transaction:

- The candles are read **before** the ticks. If another process changes a candle in the meantime, the concurrency token detects this, and the save is repeated with the current data.
- The daily maintenance recalculates the candles of all days that still have ticks. Only then does it delete old ticks.

## Alternatives

- **Update the previous candle:** needs less data, but causes the errors described above.
- **Calculate candles only once per day:** the current day would have no candle, but the live prices need it for the open, high, and low.
- **Calculate candles for every request:** impossible after the ticks have been deleted.

## Consequences

- The result is always the same, no matter when, how often, or in which order prices are saved.
- Every save reads all ticks of the day. With an index, this takes about 33 ms, measured with 841,000 ticks in the table.
- Once the ticks of a day have been deleted, its candle can no longer be calculated. The import therefore ignores quotes that are that old.
