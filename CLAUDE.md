# SharpId

Standalone .NET 10 OpenID Connect server shipped as a Docker image.

## Pointers

- [docs/design.md](docs/design.md): the approved design. Read the relevant section before planning or building a slice.
- [docs/adr/](docs/adr/): reasons behind surprising decisions. Read before changing one.
- [GLOSSARY.md](GLOSSARY.md): canonical terms. Use them in code, issues and PRs.

## Workflow

Every GitHub issue is one slice and moves through **Plan -> Develop -> Test**:

1. **Plan**: post a short plan as a comment on the issue.
2. **Develop**: work on a `feature/<issue>-<short-name>` branch.
3. **Test**: unit, architecture and integration suites are green, then open a PR that closes the issue.

The design is the contract. When work needs anything outside it, stop and get the owner's confirmation before writing that code. The owner approves and merges PRs.

Talk to the owner in Turkish. Write code, comments, commits, issues, PRs and docs in English. Commits follow Conventional Commits; PRs are squash merged.

## Architecture rules

Dependencies point inward: `Api -> Infrastructure, Persistence -> Application -> Domain`. `SharpId.Architecture.Tests` enforces these rules, so extend it whenever a new rule appears.

- Entities live in `SharpId.Domain`, which references no framework packages.
- Controllers live in `SharpId.Api/Controllers` and call Application services only.
- Application services reach data through `IRepository`-derived contracts defined in `SharpId.Application`.
- Repositories expose materialized results, and `IUnitOfWork` owns saving.
- `SharpIdDbContext` is reached from repository classes and the `SharpId.Persistence.Context` namespace only. The sole exception is [ADR-0001](docs/adr/0001-openiddict-ef-core-stores.md).
- Mapster maps entity to DTO. Writes go through Domain methods.
- Personal data is encrypted at rest through `IFieldEncryptor`. Logs identify users by ID only.

## Code style

- Comments are rare and explain why. XML summaries are one short sentence.
- All package versions live in `Directory.Packages.props`.
- Every feature ships with tests in the same PR.
