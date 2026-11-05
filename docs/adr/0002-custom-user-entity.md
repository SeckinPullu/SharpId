# Own User entity instead of ASP.NET Core Identity

ASP.NET Core Identity would give us lockout and TOTP for free, but `IdentityUser` adds a framework dependency to Domain, `UserManager` and `UserStore` bypass the repository rule, and its normalized email lookups fit poorly with encrypted fields. We own the `User` entity and write and test that logic ourselves. `Microsoft.Extensions.Identity.Core` is used for its `PasswordHasher` only, behind our `IPasswordHasher`.
