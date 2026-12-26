# 9. Write migrations that can be repeated

**Status:** accepted

## Context

The API and the Worker update the database themselves, with EF Core migrations. This keeps the setup simple: a new version only has to be started.

MySQL cannot undo changes of tables. It saves each one immediately, even inside a transaction. But EF Core only records a whole migration, at its end. If the process stops in between, for example because the computer is turned off, the next start runs the migration again from the beginning. It then fails at the first change that has already been made, such as `Can't DROP 'ch'`. Without manual repairs, no further start would work.

## Decision

- Every change in a migration is skipped if it has already been made. `RepeatableChanges` contains methods for this. MySQL does not support, for example, `DROP COLUMN IF EXISTS`, so they check the current tables first.
- A test stops all migrations after the first, the second, the third command, and so on. After each interruption, the next start must finish them, with exactly the same tables as without an interruption.
- A single change can take up to 10 minutes instead of 30 seconds. Otherwise, a change of a large table could be canceled at every start.

## Alternatives

- **One change per migration:** still leaves the moment between the change and its record. A change of a large table can also continue on the server after the process has stopped.
- **Repairing the database manually:** needs exact knowledge of the migration, and the API and the Worker do not run until then.
- **A separate program for the migrations:** would have the same problem and make the setup more complex.
- **PostgreSQL:** can undo changes of tables, but switching would be a large change (see [record 2](0002-mysql-provider.md)).

## Consequences

- An interrupted update simply continues with the next start.
- EF Core creates new migrations without these checks, so their `Up` method has to be changed by hand. The test notices it if this is forgotten.
- The checks make the generated SQL longer. The resulting tables are the same as with the original migrations of EF Core.
