using System.Reflection;

namespace SharpId.Architecture.Tests;

public sealed class LayeringTests
{
    private static readonly Assembly DomainAssembly = typeof(Domain.AssemblyMarker).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(Application.AssemblyMarker).Assembly;
    private static readonly Assembly PersistenceAssembly = typeof(Persistence.AssemblyMarker).Assembly;
    private static readonly Assembly PostgreSqlAssembly = typeof(Persistence.PostgreSql.AssemblyMarker).Assembly;
    private static readonly Assembly SqlServerAssembly = typeof(Persistence.SqlServer.AssemblyMarker).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(Infrastructure.AssemblyMarker).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    private static readonly Assembly[] LayersAbovePersistence =
        [DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly];

    private static readonly Assembly[] AllAssemblies =
    [
        DomainAssembly, ApplicationAssembly, PersistenceAssembly, PostgreSqlAssembly,
        SqlServerAssembly, InfrastructureAssembly, ApiAssembly,
    ];

    public static TheoryData<string> PersistenceAssemblyNames =>
        new(AssemblyName(PersistenceAssembly), AssemblyName(PostgreSqlAssembly), AssemblyName(SqlServerAssembly));

    public static TheoryData<string> ProviderAssemblyNames =>
        new(AssemblyName(PostgreSqlAssembly), AssemblyName(SqlServerAssembly));

    [Theory]
    [InlineData("SharpId.Api.Controllers.Admin.AdminControllerBase")]
    public void Api_types_named_by_the_rules_exist(string typeName) =>
        Assert.NotNull(ApiAssembly.GetType(typeName));

    [Theory]
    [InlineData("SharpId.Persistence.Context.SharpIdDbContext")]
    public void Persistence_types_named_by_the_rules_exist(string typeName) =>
        Assert.NotNull(PersistenceAssembly.GetType(typeName));

    [Theory]
    [InlineData("SharpId.Application.Abstractions.Persistence.IRepository`1")]
    [InlineData("SharpId.Application.Abstractions.Persistence.IUnitOfWork")]
    [InlineData("SharpId.Application.Abstractions.Email.IEmailSender")]
    [InlineData("SharpId.Application.Abstractions.Security.IUserTokenGenerator")]
    public void Application_types_named_by_the_rules_exist(string typeName) =>
        Assert.NotNull(ApplicationAssembly.GetType(typeName));

    [Fact]
    public void Domain_references_only_the_base_class_library() =>
        Assert.Empty(SharpIdRules.DisallowedDomainReferences(DomainAssembly));

    [Fact]
    public void Application_references_only_approved_assemblies() =>
        Assert.Empty(SharpIdRules.DisallowedApplicationReferences(ApplicationAssembly));

    [Theory]
    [MemberData(nameof(PersistenceAssemblyNames))]
    public void Persistence_is_independent_of_infrastructure_and_api(string assemblyName) =>
        Assert.Empty(SharpIdRules.PersistenceDependencyViolations(Assembly.Load(assemblyName)));

    [Fact]
    public void Infrastructure_is_independent_of_persistence_and_api() =>
        Assert.Empty(SharpIdRules.InfrastructureDependencyViolations(InfrastructureAssembly));

    [Fact]
    public void Controllers_depend_on_application_services_and_dtos_only() =>
        Assert.Empty(SharpIdRules.ControllerDependencyViolations(ApiAssembly));

    [Fact]
    public void Controllers_live_in_the_controllers_namespace() =>
        Assert.Empty(SharpIdRules.MisplacedControllers(ApiAssembly));

    [Fact]
    public void Admin_controllers_derive_from_the_admin_base() =>
        Assert.Empty(SharpIdRules.AdminControllersWithoutAdminBase(ApiAssembly));

    [Fact]
    public void Admin_controllers_exist_for_the_admin_rule_to_check() =>
        Assert.Contains(ApiAssembly.GetTypes(), type => type.FullName == "SharpId.Api.Controllers.Admin.ClientsController");

    [Fact]
    public void DbContext_is_used_by_repositories_and_context_namespace_within_persistence() =>
        Assert.Empty(SharpIdRules.DbContextUsersInPersistence(PersistenceAssembly));

    [Theory]
    [MemberData(nameof(ProviderAssemblyNames))]
    public void DbContext_is_used_by_migrations_only_within_providers(string assemblyName) =>
        Assert.Empty(SharpIdRules.DbContextUsersInProvider(Assembly.Load(assemblyName), assemblyName));

    [Fact]
    public void Layers_above_persistence_cannot_see_its_internals() =>
        Assert.Empty(LayersAbovePersistence.SelectMany(SharpIdRules.PersistenceInternalsUsers));

    [Fact]
    public void OpenIddict_stores_stay_inside_persistence() =>
        Assert.Empty(LayersAbovePersistence.SelectMany(SharpIdRules.OpenIddictEfStoreUsers));

    [Fact]
    public void Domain_and_application_never_depend_on_openiddict() =>
        Assert.Empty(new[] { DomainAssembly, ApplicationAssembly }.SelectMany(SharpIdRules.OpenIddictUsers));

    [Fact]
    public void Only_persistence_and_infrastructure_encrypt_fields() =>
        Assert.Empty(new[] { ApplicationAssembly, ApiAssembly, DomainAssembly }.SelectMany(SharpIdRules.FieldEncryptorUsers));

    [Fact]
    public void Only_infrastructure_uses_aspnetcore_identity() =>
        Assert.Empty(AllAssemblies.Where(assembly => assembly != InfrastructureAssembly).SelectMany(SharpIdRules.AspNetCoreIdentityUsers));

    [Fact]
    public void Infrastructure_uses_aspnetcore_identity_for_password_hashing() =>
        Assert.Contains("SharpId.Infrastructure.Security.Pbkdf2PasswordHasher", SharpIdRules.AspNetCoreIdentityUsers(InfrastructureAssembly));

    [Fact]
    public void Only_the_caching_namespace_uses_the_distributed_cache() =>
        Assert.Empty(AllAssemblies.SelectMany(SharpIdRules.DistributedCacheUsers));

    // Without real users the rule above would pass for a misspelt dependency too.
    [Theory]
    [InlineData("SharpId.Infrastructure.Caching.DistributedCacheService", "Microsoft.Extensions.Caching.Distributed")]
    [InlineData("SharpId.Infrastructure.Caching.RedisConfiguration", "StackExchange.Redis")]
    public void The_caching_namespace_uses_the_distributed_cache_and_redis(string type, string dependency) =>
        Assert.Contains(type, ArchitectureRule.FindDependents(InfrastructureAssembly, dependency));

    [Fact]
    public void Only_the_email_namespace_uses_mailkit() =>
        Assert.Empty(AllAssemblies.SelectMany(SharpIdRules.MailKitUsers));

    [Fact]
    public void The_email_namespace_uses_mailkit() =>
        Assert.Contains("SharpId.Infrastructure.Email.SmtpEmailSender", ArchitectureRule.FindDependents(InfrastructureAssembly, "MailKit"));

    [Fact]
    public void Only_infrastructure_uses_qrcoder() =>
        Assert.Empty(AllAssemblies.SelectMany(SharpIdRules.QrCoderUsers));

    [Fact]
    public void Infrastructure_uses_qrcoder() =>
        Assert.Contains("SharpId.Infrastructure.Security.QrCodeRenderer", ArchitectureRule.FindDependents(InfrastructureAssembly, "QRCoder"));

    [Fact]
    public void Only_the_client_metadata_namespace_makes_outbound_http_requests() =>
        Assert.Empty(AllAssemblies.Where(assembly => assembly != ApiAssembly).SelectMany(SharpIdRules.HttpClientUsers));

    // The probe asks this very process for its health, on a fixed loopback address.
    [Fact]
    public void Api_uses_an_http_client_for_the_health_probe_only() =>
        Assert.All(
            SharpIdRules.HttpClientUsers(ApiAssembly), type => Assert.StartsWith("SharpId.Api.Hosting.HealthProbe", type, StringComparison.Ordinal));

    [Fact]
    public void The_client_metadata_namespace_uses_an_http_client() =>
        Assert.Contains(
            "SharpId.Infrastructure.ClientMetadata.ClientMetadataFetcher",
            ArchitectureRule.FindDependents(InfrastructureAssembly, "System.Net.Http"));

    [Fact]
    public void Outer_layers_implement_only_application_abstractions() =>
        Assert.Empty(new[] { PersistenceAssembly, InfrastructureAssembly, ApiAssembly }
            .SelectMany(SharpIdRules.ImplementationsOfApplicationTypesOutsideAbstractions));

    // Without real implementations the rule above would pass for a misspelt namespace too.
    [Theory]
    [InlineData("SharpId.Infrastructure.Email.EmailQueue")]
    [InlineData("SharpId.Infrastructure.Security.UserTokenGenerator")]
    public void Infrastructure_implements_the_email_abstractions(string type) =>
        Assert.Contains(
            InfrastructureAssembly.GetType(type)!.GetInterfaces(),
            contract => contract.Namespace!.StartsWith("SharpId.Application.Abstractions.", StringComparison.Ordinal));

    [Theory]
    [InlineData("SharpId.Infrastructure.Security.TotpService")]
    [InlineData("SharpId.Infrastructure.Security.QrCodeRenderer")]
    public void Infrastructure_implements_the_mfa_abstractions(string type) =>
        Assert.Contains(
            InfrastructureAssembly.GetType(type)!.GetInterfaces(),
            contract => contract.Namespace == "SharpId.Application.Abstractions.Security");

    [Fact]
    public void DbContext_types_live_in_the_context_namespace() =>
        Assert.Empty(AllAssemblies.SelectMany(SharpIdRules.MisplacedDbContexts));

    [Fact]
    public void Repository_contracts_live_in_their_namespace() =>
        Assert.Empty(SharpIdRules.MisplacedRepositoryContracts(ApplicationAssembly));

    [Fact]
    public void Repositories_namespace_holds_repositories_only() =>
        Assert.Empty(SharpIdRules.NonRepositoriesInRepositoriesNamespace(PersistenceAssembly));

    private static string AssemblyName(Assembly assembly) => assembly.GetName().Name!;
}
