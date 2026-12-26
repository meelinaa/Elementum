# Elementum.Api — REST API Endpoints

Base URL for all API routes: **`/api/v1`**.  
All business responses are JSON and mapped to dedicated DTOs from `Elementum.Contracts`.  
The API is **public and read-only** (no authentication). Protection against overload is IP rate limiting — see [Rate Limiting & Error Responses](#rate-limiting--error-responses).

---

## Health Checks

Liveness and readiness probes for Docker, Kubernetes, and orchestrators (outside `/api/v1`).

| Method | Path | Purpose | Description |
|--------|------|---------|-------------|
| GET | `/health/live` | **Liveness Probe** | Always returns `200 OK` (process is alive). |
| GET | `/health/ready` | **Readiness Probe** | Verifies database connectivity (at most every 5 seconds); returns component health status. |

**Example Readiness Response (`200 OK`):**
```json
{
  "Status": "Healthy",
  "Checks": [
    {
      "Component": "database",
      "Status": "Healthy",
      "Description": null
    }
  ],
  "Duration": "00:00:00.0123456"
}
```

---

## Currency Parameter Behavior Matrix

| Endpoint | `currency` Parameter | Default / Omitted Behavior | Supported Values |
|---|---|---|---|
| `GET /api/v1/prices/live` | *Not applicable* | Always returns all metals in **both EUR and USD** | *None* |
| `GET /api/v1/prices/trading/{symbol}` | Optional Query (`?currency=`) | Defaults to **`EUR`** | `EUR`, `USD` (others: 400 Bad Request) |
| `GET /api/v1/history/{symbol}` | Optional Query (`?currency=`) | Returns historical records for **both EUR and USD** | `EUR`, `USD` (others: 400 Bad Request) |
| `GET /api/v1/history/{symbol}/daily` | Optional Query (`?currency=`) | Defaults to **`EUR`** | `EUR`, `USD` (others: 400 Bad Request) |

Every endpoint with a `{symbol}` supports `XAU` (gold), `XAG` (silver), `XPT` (platinum) and `XPD` (palladium), in upper or lower case. Any other symbol returns `404`. If it cannot be a symbol at all, for example because it is too long, the response is `400`.

---

## Live Prices & Trading Endpoints (`LivePricesController`)

### 1. GET `/api/v1/prices/live`

Returns the current prices of all four metals in USD and EUR. They come from the metals API and not from the database. They are usually a few minutes old, and the API caches them for up to 5.5 minutes. `timestamp` contains their exact time.

- **HTTP Caching:** `Cache-Control: public, max-age=30, stale-while-revalidate=60` and `ETag` (see [Conditional Requests](#conditional-requests-etag)). The API calculates the prices at most every 30 seconds.
- **Response:** `200 OK` → `LiveMarketOverviewDto`

**Payload Schema (`200 OK`):**
```json
{
  "items": [
    {
      "symbol": "XAU",
      "name": "Gold",
      "priceUsd": 2639.45,
      "priceEur": 2280.30,
      "openPriceUsd": 2627.53,
      "openPriceEur": 2270.00,
      "changePercentUsd": 0.45,
      "changePercentEur": 0.45,
      "highPriceUsd": 2650.68,
      "highPriceEur": 2290.00,
      "lowPriceUsd": 2615.95,
      "lowPriceEur": 2260.00,
      "prevCloseUsd": 2621.74,
      "prevCloseEur": 2265.00
    }
  ],
  "exchangeRateEurUsd": 1.1575,
  "timestamp": 1787056200
}
```

The values are calculated as described for the trading endpoint below. Missing values are `null`. `changePercentUsd` and `changePercentEur` are the change since the open of the day. `timestamp` is the time of the prices in seconds (Unix time, UTC). `exchangeRateEurUsd` is the number of US dollars for one euro.

---

### 2. GET `/api/v1/prices/trading/{symbol}?currency={currency}`

Returns the trading analysis of one metal: its current price, the open, high, low, and change of the day, a comparison with the previous close, and the volatility.  
*(Also available via backwards-compatible alias `GET /api/v1/prices/live/trading/{symbol}`)*.

- **Route Parameter:** `symbol` (e.g. `XAU`, `XAG`, `XPT`, `XPD`)
- **Query Parameter:** `currency` (optional: `EUR` [default] or `USD`; other values return `400 ValidationProblemDetails`)
- **HTTP Caching:** same as for the live prices
- **Response:** `200 OK` → `TradingPriceDto`

**Payload Schema:**
```json
{
  "symbol": "XAU",
  "metalName": "Gold",
  "exchange": "EDELMETALLE",
  "currency": "EUR",
  "entryDate": "2026-08-18",
  "referenceTimestamp": 1787056200,
  "price": 2280.30,
  "prevClosePrice": 2265.00,
  "openPrice": 2270.00,
  "lowPrice": 2260.00,
  "highPrice": 2290.00,
  "change": 10.30,
  "changePercent": 0.45,
  "differencePrevClose": 15.30,
  "volatilityRange": 30.00,
  "volatilityPercent": 1.33,
  "status": "bullish",
  "exchangeRateEurUsd": 1.1575
}
```

**How the values are calculated:**

| Field | Calculation |
|-------|-------------|
| `entryDate` | UTC day of the quote's own timestamp (`referenceTimestamp`), not of the server clock |
| `openPrice` | First saved price of this day |
| `highPrice`, `lowPrice` | Highest and lowest saved price of this day, including the current price |
| `prevClosePrice` | Last saved price of the latest earlier day with data, up to 7 days back |
| `change`, `changePercent` | Change since `openPrice`, absolute and in percent |
| `differencePrevClose` | Change since `prevClosePrice` |
| `status` | `bullish` if `price` is higher than `prevClosePrice`, `bearish` if it is lower, otherwise `unchanged` |
| `volatilityRange`, `volatilityPercent` | `highPrice` - `lowPrice`, absolute and in percent of `lowPrice` |
| `exchangeRateEurUsd` | US dollars for one euro, from the same quote |

Percentages have two decimals. A 5 is always rounded away from zero (`0.125` to `0.13`, and `-0.125` to `-0.13`).

**Missing values are `null`.** They would look wrong as a price that has not changed:

- **No saved price of this day**, for example between midnight (UTC) and the first import: `openPrice`, `highPrice`, `lowPrice`, `change`, `changePercent`, `volatilityRange`, and `volatilityPercent`
- **No saved price of the 7 days before:** `prevClosePrice`, `differencePrevClose`, and `status`

---

## Price History Endpoints (`PriceHistoryController`)

### 3. GET `/api/v1/history/{symbol}`

Returns a **bounded** historical tick page for a metal. Unbounded dumps are rejected by a date window plus a hard `take` cap.

- **Route Parameter:** `symbol` (e.g. `XAU`, `XAG`)
- **Query Parameters:**
  - `currency` (optional: `USD` or `EUR`; omitted = all currencies; other values return `400`)
  - `from` / `to` (optional, ISO `yyyy-MM-dd`). Without `to`, the range ends today, and without `from`, it contains 30 UTC days. Dates before 2000-01-01 and in the future are not allowed, and `from` cannot be after `to`.
  - `skip` (optional, default `0`, must be ≥ 0)
  - `take` (optional, default `500`). Values above **2000** are **clamped** to 2000 (HTTP 200, not 400).
- **Timeout Policy:** `DataCruncher` (60s)
- **Response:** `200 OK` → `PriceHistoryPageDto`

**Example:** `GET /api/v1/history/XAU?from=2026-01-01&to=2026-02-01&take=500&skip=0`

**Payload Schema:**
```json
{
  "items": [
    {
      "id": 42,
      "metalId": 1,
      "currency": "USD",
      "symbol": "XAUUSD",
      "referenceTimestamp": 1787056200,
      "entryDate": "2026-08-18",
      "price": 2639.45,
      "metal": {
        "id": 1,
        "symbol": "XAU",
        "name": "Gold"
      }
    }
  ],
  "skip": 0,
  "take": 1,
  "totalCount": 3,
  "hasMore": true,
  "from": "2026-07-20",
  "to": "2026-08-18",
  "nextPageUrl": "/api/v1/history/XAU?from=2026-07-20&to=2026-08-18&skip=1&take=1&currency=USD",
  "prevPageUrl": null
}
```

`nextPageUrl` is `null` on the last page and `prevPageUrl` on the first. Both links keep all filters, including the default dates. The example shows `?currency=USD&take=1`.

> **Ticks are temporary:** the Worker deletes them after `WorkerSchedule:RetentionDays` (7 days by default). Use the daily candles for longer periods.

---

### 4. GET `/api/v1/history/{symbol}/daily`

Returns the **daily candles** of a metal, e.g. for charts. Unlike the ticks, candles are kept permanently.

- **Route Parameter:** `symbol` (e.g. `XAU`, `XAG`)
- **Query Parameters:**
  - `currency` (optional: `EUR` [default] or `USD`; other values return `400`)
  - `from` / `to` (optional, ISO `yyyy-MM-dd`). The same rules as for the ticks apply, and the range can be at most 366 days long.
- **HTTP Caching:** `Cache-Control: public, max-age=60` and `ETag` (see [Conditional Requests](#conditional-requests-etag))
- **Response:** `200 OK` → `DailyCandlesDto`

**Example:** `GET /api/v1/history/XAU/daily?currency=EUR&from=2026-08-17&to=2026-08-18`

**Payload Schema:**
```json
{
  "symbol": "XAU",
  "currency": "EUR",
  "from": "2026-08-17",
  "to": "2026-08-18",
  "items": [
    { "date": "2026-08-17", "open": 2250.10, "high": 2268.40, "low": 2245.90, "close": 2265.00 },
    { "date": "2026-08-18", "open": 2270.00, "high": 2290.00, "low": 2260.00, "close": 2280.30 }
  ]
}
```

Each candle covers one UTC day, and the list is sorted by date. Days without data are missing. The candle of the current day changes with every import, and its `close` is the latest saved price.

---

## Conditional Requests (ETag)

The live prices, the trading analysis, and the daily candles have an `ETag` header, for example `W/"0f3a…"`. It is calculated from the content, so every change results in a new value.

Clients can send it back in the `If-None-Match` header of their next request. If nothing has changed, the response is `304 Not Modified` without a body.

---

## Rate Limiting & Error Responses

### HTTP 429 Too Many Requests
If a client exceeds the configured request limit (e.g. >100 req / min), the API immediately responds with status `429` and a `ProblemDetails` document (RFC 9457, formerly RFC 7807). The limit applies to an IPv4 address or an IPv6 network (`/64`). Health probes are not limited.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.20",
  "title": "Too Many Requests",
  "status": 429,
  "detail": "Rate limit exceeded. Please try again later.",
  "instance": "GET /api/v1/prices/live"
}
```

### HTTP 400 Validation Error
The request contains an invalid value, e.g. an unsupported currency, an impossible date, or text instead of a number (`skip=abc`). `errors` lists every problem with the name of the parameter.

```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "instance": "/api/v1/history/XAU",
  "errors": {
    "Currency": ["Currency must be USD or EUR."]
  }
}
```

### HTTP 404 Unknown Metal
```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.4",
  "title": "Resource not found",
  "status": 404,
  "detail": "There is no metal with the symbol 'ABC'. Supported symbols: XAU, XAG, XPT, XPD.",
  "instance": "GET /api/v1/history/ABC",
  "traceId": "00-62192b2cd0e8c6c80cc919a471b9e876-477e12c27fc20233-00"
}
```

### HTTP 500 Internal Server Error
An unexpected error in the API, for example because the database is down. The response does not contain internal details. They are in the log, together with the [correlation ID](#correlation-id).

```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.6.1",
  "title": "An error occurred",
  "status": 500,
  "instance": "GET /api/v1/history/XAU",
  "traceId": "00-62192b2cd0e8c6c80cc919a471b9e876-477e12c27fc20233-00"
}
```

### HTTP 502, 503, and 504 Upstream Errors
These affect live prices and trading, which need current data from the metals API:

| Status | Title | Meaning |
|--------|-------|---------|
| `502` | `Upstream service error` | The metals API failed or sent an empty, incomplete, invalid, or implausible response. |
| `503` | `Service unavailable` | The metals API has failed several times in a row, so it gets a short break. `Retry-After` says when it ends. |
| `504` | `Gateway timeout` | The metals API did not answer in time, or the request took too long (`Retry-After: 5`). The request limit also applies to the price history. |

```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.6.3",
  "title": "Upstream service error",
  "status": 502,
  "instance": "GET /api/v1/prices/live",
  "traceId": "00-62192b2cd0e8c6c80cc919a471b9e876-477e12c27fc20233-00"
}
```

### Correlation ID
Every response has an `X-Correlation-Id` header. The same ID is in the log entries of the request, which makes it easy to find them. The only exceptions are database queries and calls of the metals API whose result is cached, because parallel requests share them. Clients can send their own ID in `X-Correlation-Id` or `X-Request-Id`: 1 to 64 letters, digits, or the characters `.` `_` `:` `-`. Any other value is replaced with a new ID.

---

## Summary Table

| Method | Route | Controller | Description |
|--------|-------|------------|-------------|
| GET | `/health/live` | HealthCheck | Liveness probe (process-up). |
| GET | `/health/ready` | HealthCheck | Readiness probe (database connectivity). |
| GET | `/api/v1/prices/live` | `LivePricesController` | Current prices of all metals in USD and EUR. |
| GET | `/api/v1/prices/trading/{symbol}` | `LivePricesController` | Trading analysis of one metal (alias: `/api/v1/prices/live/trading/{symbol}`). |
| GET | `/api/v1/history/{symbol}` | `PriceHistoryController` | Paged historical ticks (`from`/`to`, `skip`/`take`). |
| GET | `/api/v1/history/{symbol}/daily` | `PriceHistoryController` | Daily candles of up to 366 days (`from`/`to`). |
