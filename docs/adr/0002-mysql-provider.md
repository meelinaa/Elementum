# 2. Keep EF Core 9 for now, with a tested alternative

**Status:** replaced by [record 8](0008-dotnet-11-and-ef-core-10.md) on 2026-11-30

## Context

Elementum runs on .NET 10, which is supported until November 2028. For MySQL, it uses EF Core 9 with the provider `Pomelo.EntityFrameworkCore.MySql`. EF Core 9 runs on .NET 10 without problems, but its support **ended on 2026-11-10**. There will be no more security updates for it.

Pomelo is by far the most widely used MySQL provider, with about 147 million downloads. Its latest version is 9.0.0, and there is no version for EF Core 10, not even as a preview (as of 2026-11-29).

## Decision

Elementum keeps EF Core 9.0.23 (the latest version of EF Core 9) and Pomelo 9.0.0 for now:

- Neither package has a known vulnerability. The CI checks this on every push and fails if there is a serious one.
- Both are only used inside `Elementum.Infrastructure`, so a change does not affect the rest of the code.

As soon as Pomelo supports EF Core 10, Elementum switches to it. It switches to the **tested alternative** below if one of these happens first:

- A vulnerability in EF Core 9 or Pomelo 9 becomes known.
- There is still no suitable version of Pomelo in March 2027.

## Alternatives

- **`Microting.EntityFrameworkCore.MySql`** is a fork of Pomelo with the same API, and it supports EF Core 10. On 2026-11-29, Elementum was tested with version 10.0.14 and EF Core 10.0.15: it compiled **without any code changes, and all 805 tests passed**, including those with a real MySQL database and all migrations. The fork is maintained by a single company and is used much less often (about 2 million downloads). It is the tested alternative.
- **`MySql.EntityFrameworkCore`** is Oracle's official provider and supports EF Core 10. It uses a different driver, which is licensed under the GPL (with an exception for open-source projects), and different settings for migrations. All migrations would have to be created again. It was not tested.
- **PostgreSQL with Npgsql** is usually available for a new EF Core version right away. However, every existing installation would have to move its data to another database.

## Consequences

- Elementum currently uses a version of EF Core without support. This is a known and limited risk.
- Switching to the tested alternative only takes changes to the package names and versions. If it causes problems, it can be reversed in the same way.
