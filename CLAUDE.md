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

Dependencies point inward: `Api -> Infrastructure, Persistence -> Application -> Domain`. `SharpId.Architecture.Tests` enforces these rules, so extend it whenever a new rule appears: add the rule to `SharpIdRules`, a fixture that breaks it, and a real-assembly check in `LayeringTests`. NetArchTest counts string constants as dependencies, so a string naming a forbidden namespace fails its rule.

- Entities live in `SharpId.Domain`, which references no framework packages.
- Controllers live in `SharpId.Api/Controllers` and call Application services only.
- Application services reach data through `IRepository`-derived contracts defined in `SharpId.Application`.
- Repositories expose materialized results, and `IUnitOfWork` owns saving.
- Every write goes through tracked entities and `IUnitOfWork`: no `ExecuteUpdate`, `ExecuteDelete` or raw SQL outside migrations. No test enforces this; plans and code follow it, and a rule that seriously hampers development is raised with the owner.
- Only the places listed under [DbContext access](docs/design.md#dbcontext-access) reach `SharpIdDbContext`.
- Mapster maps entity to DTO. Writes go through Domain methods.
- Only `SharpId.Infrastructure.Caching` reaches the distributed cache; everything else goes through `ICacheService`. Personal data, secrets and their hashes, tokens and security state never enter the cache, which is not encrypted.
- Personal data is encrypted at rest: mark the property with `IsEncrypted("<Entity>.<Property>")` in its EF configuration. That context string is part of the stored ciphertext, so keep it unchanged even when the property is renamed. Logs identify users by ID only.

## Migrations

A model change needs a migration in both providers. Run this once per provider project, after `dotnet tool restore`:

`dotnet ef migrations add <Name> --project <provider> --startup-project <provider> --output-dir Migrations`

## Code style

- Comments are rare and explain why. XML summaries are one short sentence.
- All package versions live in `Directory.Packages.props`.
- Every feature ships with tests in the same PR.
