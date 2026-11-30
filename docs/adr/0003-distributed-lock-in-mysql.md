# 3. Store the distributed lock in MySQL

**Status:** accepted

## Context

Several Workers can run at the same time, for example during a deployment. Only one of them should import prices. If it crashes, another one must be able to take over.

## Decision

The lock is a row in the table `distributed_locks`:

- It is valid for 30 seconds and is renewed every 15 seconds during an import.
- An expired lock can be taken over. A concurrency token makes sure that only one Worker succeeds.
- If a Worker loses its lock, for example because the database was unreachable for too long, it stops the import immediately.

The data is safe even if two imports overlap: a unique index prevents duplicate ticks, and candles are protected by a concurrency token (see [record 4](0004-candles-from-all-ticks.md)).

## Alternatives

- **Redis:** would make Redis a required part of the system just for the lock. Without MySQL, no import is possible anyway, so a lock in MySQL adds no new risk.
- **`GET_LOCK` in MySQL:** belongs to one database connection. It would have to stay open during the whole import and would not work with connection pooling.
- **A single Worker without a lock:** nothing would prevent a second one from being started by mistake.

## Consequences

- No additional infrastructure is needed.
- After a crash, it can take up to 30 seconds until another Worker can start an import.
- A Worker that could not get the lock tries again a minute later. If the first import is finished by then, it also imports the current prices. This is not necessary, but it does not harm the data.
- The Workers compare the end of the lock with their own clocks, so these must not differ by more than a few seconds. Servers usually synchronize their clocks automatically.
