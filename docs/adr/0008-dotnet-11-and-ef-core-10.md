# 8. Use .NET 11, and EF Core 10 with the Microting provider

**Status:** accepted on 2026-11-30, replaces [record 2](0002-mysql-provider.md), next review in February 2027

## Context

Elementum ran on .NET 10 with EF Core 9 and the MySQL provider Pomelo. The support for EF Core 9 ended on 2026-11-10, and Pomelo still does not support a newer version. Record 2 already contains a tested alternative: `Microting.EntityFrameworkCore.MySql`, a fork of Pomelo with the same API.

These facts matter as well (as of 2026-11-30):

- .NET 11 was released on 2026-11-10. Microsoft [supports it](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) until **2028-11-14, just as long as .NET 10**, although only .NET 10 is a version with long-term support (LTS).
- EF Core 10 also runs on .NET 11 and is supported until November 2028.
- The EF Core documentation now [names Microting's package](https://learn.microsoft.com/en-us/ef/core/what-is-new/nuget-packages) as the provider for MySQL.

## Decision

- All projects use **.NET 11**. The version is only set in `Directory.Build.props`.
- Elementum uses **EF Core 10.0.15 with the Microting provider 10.0.14**. The provider accepts all later updates of EF Core 10.

The switch to EF Core 10 did not need any code changes, and these checks passed:

- All tests, including those with a real MySQL database and all migrations.
- The SQL script of all migrations creates the same tables. Only the EF Core version in it is different, and each migration has its own transaction.
- A database with data of the previous version was updated. All prices and candles were kept.

## Alternatives

- **Staying on .NET 10** would not extend the support. The later step to .NET 12, the next LTS version, would also be larger.
- **EF Core 11** was also tested, with the Microting provider 11.0.0 and the MySQL driver MySqlConnector 3.0.0. No code changes were needed, all tests passed, and the SQL script was the same, except for the EF Core version. But all three were less than three weeks old, and the driver is a new major version with breaking changes. EF Core 11 is not supported longer than EF Core 10, and Elementum does not need its new features.
- **`MySql.EntityFrameworkCore`** (Oracle) **and PostgreSQL:** The reasons against them in record 2 still apply.

## Consequences

- .NET and EF Core have security updates until November 2028.
- The provider is maintained by a single company, which probably only updates its newest major version. Once there was a version for EF Core 10, there were no more updates for EF Core 9. Since the version for EF Core 11, there has been none for EF Core 10. Elementum therefore switches to EF Core 11 as soon as it and the provider have had their first updates. If an important fix is only available there, it switches earlier. Only the package versions have to be changed.
- New major versions of EF Core, `dotnet-ef`, and the provider must be installed together. Dependabot therefore does not suggest them. `Directory.Packages.props` also sets the version of `Microsoft.EntityFrameworkCore.Relational`. Otherwise, the provider could bring an older one with it.
- Like Pomelo, the provider has a [known bug](https://github.com/microting/Pomelo.EntityFrameworkCore.MySql/issues/493): `ExecuteDelete` can delete the wrong rows if the query contains `OrderBy` or `Take` and also a subquery that refers to the deleted table, for example with `Any`. Elementum does not use such a query, and none may be added until the bug is fixed.
- On computers with an x64 processor, .NET 11 [needs](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements) one that supports x86-64-v2, for example any processor that Windows 11 supports. Virtual machines must also provide these features.
