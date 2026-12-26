# 5. Offer the API without authentication

**Status:** accepted

## Context

The API returns prices of precious metals and values calculated from them. The upstream provider publishes the same prices without authentication. There are no user accounts, no personal data, and no endpoints that change anything.

## Decision

The API has no authentication. It protects its **availability** instead:

- A rate limit per IP address. For IPv6, it applies to a whole `/64` network, because even a private internet connection has at least one. Otherwise, a client could simply use another one of its addresses.
- `X-Forwarded-For` is only accepted from configured proxies, so clients cannot forge their address.
- Caching and time limits, so many requests do not lead to many database queries or upstream calls.
- Strict security headers. Except during local development, only configured websites may read the responses (CORS).

## Alternatives

- **API keys:** would not protect any data. Anyone could get a key, or find the key of a web page in the browser.
- **User accounts (OAuth):** would mean storing personal data, without any need for it.

## Consequences

- The API is easy to use, for example directly in the browser or in the API reference.
- Users behind the same IPv4 address or in the same IPv6 network share one limit. Each API instance counts on its own.
- Many connections have more than one IPv6 network, for example a `/56` with 256 of them. Their users can use several limits. The caches still keep the load on the database and the upstream low.
- Personal data or endpoints that change something would need authentication. Adding them requires a new decision.
