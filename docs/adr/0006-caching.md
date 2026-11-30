# 6. Cache with HybridCache, and make Redis optional

**Status:** accepted

## Context

Most requests ask for the same data: the current prices. The upstream only provides new prices every few minutes and must not be called for every request. When a cached value expires, many requests can arrive at the same time, and all of them would then load the same data (cache stampede).

Redis can share cached data between several API instances. Small installations should not need it.

## Decision

Caching is done with Microsoft's `HybridCache`, in decorators around the use cases:

| Data | Duration | Memory | Redis |
|------|----------|--------|-------|
| Upstream quotes | 5 minutes | yes | no |
| Live prices and trading analysis | 30 seconds | yes | no |
| History and daily candles | 60 seconds | yes | if configured |

- Parallel requests for the same data share one call. This call has its own service scope, so it continues for the other requests if the one that started it is canceled. A call for a quote even continues if all requests are canceled, and new requests join it. So its quote is not lost, and the circuit breaker below sees every failure.
- Cached objects are immutable, so all requests can share one instance instead of copying it.
- Quotes do not use Redis. A quote from Redis could already be almost 5 minutes old, and the memory cache would keep it for up to 5 more minutes.
- If Redis is down, requests continue immediately without it.
- Errors are not cached, so a single failure does not affect later requests. But after two failed calls for a quote in a row, a circuit breaker gives the upstream a break of 30 seconds. Otherwise, almost every request would call a broken upstream again. Unlike the circuit breaker of the HTTP client, it also opens if the upstream does not answer at all or does not send a plausible quote.

## Alternatives

- **`IMemoryCache`:** has no protection against cache stampedes and no second level.
- **Output caching in ASP.NET Core:** only caches whole HTTP responses, so the code around them could not reuse the data. Unlike a decorator, it also depends on HTTP.
- **Redis as a requirement:** would make the system more complex for everyone, although a single instance does not need it.

## Consequences

- With several API instances, live prices can differ by a few minutes between them.
- New data can take up to the cache duration to become visible. For the live prices, this includes the 5 minutes for the quotes.
