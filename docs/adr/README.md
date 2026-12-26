# Architecture Decision Records

These records explain **why** Elementum is built the way it is, and which alternatives were considered. The code and the other documents describe how it works.

| Number | Decision |
|--------|----------|
| [0001](0001-hexagonal-architecture.md) | Use a hexagonal architecture and check it with tests |
| [0002](0002-mysql-provider.md) | Keep EF Core 9 for now, with a tested alternative (replaced by 0008) |
| [0003](0003-distributed-lock-in-mysql.md) | Store the distributed lock in MySQL |
| [0004](0004-candles-from-all-ticks.md) | Always calculate candles from all ticks of the day |
| [0005](0005-public-read-only-api.md) | Offer the API without authentication |
| [0006](0006-caching.md) | Cache with HybridCache, and make Redis optional |
| [0007](0007-metrics-with-otlp.md) | Send metrics with OpenTelemetry (OTLP) |
| [0008](0008-dotnet-11-and-ef-core-10.md) | Use .NET 11, and EF Core 10 with the Microting provider |
| [0009](0009-repeatable-migrations.md) | Write migrations that can be repeated |

The first seven records were written on 2026-11-29. Most of the decisions were made earlier.

## Adding a record

Copy the structure of an existing record (status, context, decision, alternatives, consequences), use the next number, and add it to the table. Do not rewrite an accepted record when a decision changes. Add a new one instead, and change the status of the old one to "replaced by …".
