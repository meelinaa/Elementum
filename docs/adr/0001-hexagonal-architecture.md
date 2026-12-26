# 1. Use a hexagonal architecture and check it with tests

**Status:** accepted

## Context

The calculation of candles and trading indicators is the core of Elementum. It should not depend on the parts around it. Those change more often: the price provider has already been replaced once, and the API and the Worker use the same rules.

Without checks, such boundaries usually disappear over time, because a direct call is always the fastest solution.

## Decision

- `Elementum.Domain` contains the rules and has no dependencies. `Elementum.Application` contains the use cases.
- Everything external is behind an interface (port): the database, the price provider, the cache, and the lock. `Elementum.Infrastructure` implements these ports. The API and the Worker call the use cases.
- The CLI is a client of the REST API. It only shares the DTOs (`Elementum.Contracts`).
- Architecture tests check the dependencies, the design of the ports, and the naming rules. They run with the unit tests, so a violation fails the build. Some of them also check a deliberate violation, to prove that the rule works.

## Alternatives

- **One project with folders:** less code, but nothing prevents wrong dependencies.
- **Classic layers (UI, logic, data):** the logic would depend on the database.

## Consequences

- The core can be tested without a database or network, so the unit tests only take a few seconds.
- A new price provider only needs a new adapter. The adapter converts its response into the quote model of the application. An architecture test makes sure that the domain and the application layer do not use JSON.
- There are more projects, interfaces, and mappings than an application of this size strictly needs. This is intended, because the project also shows how to structure a larger application.
