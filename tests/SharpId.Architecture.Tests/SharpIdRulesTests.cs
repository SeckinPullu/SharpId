using System.Reflection;

namespace SharpId.Architecture.Tests;

/// <summary>Runs each rule against the deliberate violations in Fixtures.</summary>
public sealed class SharpIdRulesTests
{
    private static readonly Assembly Fixtures = typeof(SharpIdRulesTests).Assembly;

    [Fact]
    public void Domain_rule_detects_a_reference_outside_the_allowlist() =>
        Assert.Contains("NetArchTest.Rules", SharpIdRules.DisallowedDomainReferences(Fixtures));

    [Fact]
    public void Application_rule_detects_a_reference_outside_the_allowlist() =>
        Assert.Contains("NetArchTest.Rules", SharpIdRules.DisallowedApplicationReferences(Fixtures));

    [Fact]
    public void Persistence_rule_detects_a_dependency_on_the_api() =>
        Assert.Contains("SharpId.Persistence.Helpers.ApiConsumer", SharpIdRules.PersistenceDependencyViolations(Fixtures));

    [Fact]
    public void Infrastructure_rule_detects_a_dependency_on_ef_core() =>
        Assert.Contains("SharpId.Infrastructure.Jobs.EfConsumer", SharpIdRules.InfrastructureDependencyViolations(Fixtures));

    [Theory]
    [InlineData("SharpId.Api.Controllers.ControllerUsingRepositoryContract")]
    [InlineData("SharpId.Api.Controllers.ControllerUsingEntity")]
    public void Controller_rule_detects_violations(string controller) =>
        Assert.Contains(controller, SharpIdRules.ControllerDependencyViolations(Fixtures));

    [Fact]
    public void Controller_rule_accepts_a_clean_controller() =>
        Assert.DoesNotContain("SharpId.Api.Controllers.CleanController", SharpIdRules.ControllerDependencyViolations(Fixtures));

    [Fact]
    public void Controller_placement_rule_detects_a_misplaced_controller() =>
        Assert.Contains("SharpId.Api.Misplaced.MisplacedController", SharpIdRules.MisplacedControllers(Fixtures));

    [Fact]
    public void Controller_placement_rule_accepts_a_placed_controller() =>
        Assert.DoesNotContain("SharpId.Api.Controllers.CleanController", SharpIdRules.MisplacedControllers(Fixtures));

    [Fact]
    public void Controller_placement_rule_accepts_a_controller_in_a_child_namespace() =>
        Assert.DoesNotContain("SharpId.Api.Controllers.Admin.PlacedAdminController", SharpIdRules.MisplacedControllers(Fixtures));

    [Fact]
    public void Admin_controller_rule_detects_a_controller_without_the_admin_base() =>
        Assert.Contains("SharpId.Api.Controllers.Admin.RogueAdminController", SharpIdRules.AdminControllersWithoutAdminBase(Fixtures));

    [Fact]
    public void Admin_controller_rule_accepts_a_controller_with_the_admin_base() =>
        Assert.DoesNotContain("SharpId.Api.Controllers.Admin.PlacedAdminController", SharpIdRules.AdminControllersWithoutAdminBase(Fixtures));

    [Fact]
    public void Persistence_DbContext_rule_detects_a_helper() =>
        Assert.Contains("SharpId.Persistence.Helpers.DbContextConsumer", SharpIdRules.DbContextUsersInPersistence(Fixtures));

    [Theory]
    [InlineData("SharpId.Persistence.Repositories.FixtureRepository")]
    [InlineData("SharpId.Persistence.Context.FixtureUnitOfWork")]
    public void Persistence_DbContext_rule_accepts_allowed_types(string type) =>
        Assert.DoesNotContain(type, SharpIdRules.DbContextUsersInPersistence(Fixtures));

    [Fact]
    public void Provider_DbContext_rule_detects_a_service_outside_migrations() =>
        Assert.Contains(
            "SharpId.Persistence.PostgreSql.RogueService",
            SharpIdRules.DbContextUsersInProvider(Fixtures, "SharpId.Persistence.PostgreSql"));

    [Fact]
    public void Provider_DbContext_rule_accepts_a_migration() =>
        Assert.DoesNotContain(
            "SharpId.Persistence.PostgreSql.Migrations.FixtureMigration",
            SharpIdRules.DbContextUsersInProvider(Fixtures, "SharpId.Persistence.PostgreSql"));

    [Theory]
    [InlineData("SharpId.Api.Composition.DbContextConsumer")]
    [InlineData("SharpId.Api.Composition.RepositoryConsumer")]
    [InlineData("SharpId.Infrastructure.Jobs.EfConsumer")]
    public void Persistence_internals_rule_detects_violations(string type) =>
        Assert.Contains(type, SharpIdRules.PersistenceInternalsUsers(Fixtures));

    [Fact]
    public void Persistence_internals_rule_accepts_a_call_into_the_context_namespace() =>
        Assert.DoesNotContain("SharpId.Api.Composition.RegistrationCaller", SharpIdRules.PersistenceInternalsUsers(Fixtures));

    [Fact]
    public void OpenIddict_rule_detects_a_store_user() =>
        Assert.Contains("SharpId.Infrastructure.Jobs.OpenIddictStoreConsumer", SharpIdRules.OpenIddictEfStoreUsers(Fixtures));

    [Fact]
    public void OpenIddict_rule_detects_an_application_service_using_openiddict() =>
        Assert.Contains("SharpId.Application.Services.OpenIddictClientService", SharpIdRules.OpenIddictUsers(Fixtures));

    [Fact]
    public void OpenIddict_rule_accepts_a_service_behind_an_abstraction() =>
        Assert.DoesNotContain("SharpId.Application.Services.IdentityHashingService", SharpIdRules.OpenIddictUsers(Fixtures));

    [Fact]
    public void Field_encryptor_rule_detects_a_service_encrypting_by_hand() =>
        Assert.Contains("SharpId.Application.Services.ManualEncryptionService", SharpIdRules.FieldEncryptorUsers(Fixtures));

    [Fact]
    public void Field_encryptor_rule_accepts_the_abstraction_itself() =>
        Assert.DoesNotContain("SharpId.Application.Abstractions.Security.IFieldEncryptor", SharpIdRules.FieldEncryptorUsers(Fixtures));

    [Fact]
    public void Identity_rule_detects_a_service_hashing_with_aspnetcore_identity() =>
        Assert.Contains("SharpId.Application.Services.IdentityHashingService", SharpIdRules.AspNetCoreIdentityUsers(Fixtures));

    [Theory]
    [InlineData("SharpId.Infrastructure.Jobs.DistributedCacheConsumer")]
    [InlineData("SharpId.Infrastructure.Jobs.RedisConsumer")]
    public void Distributed_cache_rule_detects_a_service_outside_the_caching_namespace(string type) =>
        Assert.Contains(type, SharpIdRules.DistributedCacheUsers(Fixtures));

    [Fact]
    public void Distributed_cache_rule_accepts_the_caching_namespace() =>
        Assert.DoesNotContain("SharpId.Infrastructure.Caching.FixtureCacheService", SharpIdRules.DistributedCacheUsers(Fixtures));

    [Fact]
    public void MailKit_rule_detects_a_service_outside_the_email_namespace() =>
        Assert.Contains("SharpId.Infrastructure.Jobs.MimeConsumer", SharpIdRules.MailKitUsers(Fixtures));

    [Fact]
    public void MailKit_rule_accepts_the_email_namespace() =>
        Assert.DoesNotContain("SharpId.Infrastructure.Email.FixtureMailer", SharpIdRules.MailKitUsers(Fixtures));

    [Fact]
    public void QrCoder_rule_detects_a_service_outside_infrastructure() =>
        Assert.Contains("SharpId.Application.Services.QrCodeConsumer", SharpIdRules.QrCoderUsers(Fixtures));

    [Fact]
    public void QrCoder_rule_accepts_infrastructure() =>
        Assert.DoesNotContain("SharpId.Infrastructure.Security.FixtureQrRenderer", SharpIdRules.QrCoderUsers(Fixtures));

    [Fact]
    public void Http_client_rule_detects_a_service_outside_the_client_metadata_namespace() =>
        Assert.Contains("SharpId.Infrastructure.Jobs.HttpConsumer", SharpIdRules.HttpClientUsers(Fixtures));

    [Fact]
    public void Http_client_rule_accepts_the_client_metadata_namespace() =>
        Assert.DoesNotContain("SharpId.Infrastructure.ClientMetadata.FixtureFetcher", SharpIdRules.HttpClientUsers(Fixtures));

    [Fact]
    public void Abstraction_rule_detects_an_implementation_of_an_application_interface_outside_the_abstractions() =>
        Assert.Contains(
            "SharpId.Infrastructure.Jobs.MisplacedSender", SharpIdRules.ImplementationsOfApplicationTypesOutsideAbstractions(Fixtures));

    [Fact]
    public void Abstraction_rule_accepts_an_implementation_of_an_abstraction() =>
        Assert.DoesNotContain(
            "SharpId.Infrastructure.Jobs.FixtureSender", SharpIdRules.ImplementationsOfApplicationTypesOutsideAbstractions(Fixtures));

    [Fact]
    public void DbContext_placement_rule_detects_a_misplaced_context() =>
        Assert.Contains("SharpId.Persistence.Data.RogueDbContext", SharpIdRules.MisplacedDbContexts(Fixtures));

    [Fact]
    public void DbContext_placement_rule_accepts_the_real_context_location() =>
        Assert.DoesNotContain("SharpId.Persistence.Context.SharpIdDbContext", SharpIdRules.MisplacedDbContexts(Fixtures));

    [Fact]
    public void Contract_placement_rule_detects_a_misplaced_repository_contract() =>
        Assert.Contains("SharpId.Application.Services.IMisplacedRepository", SharpIdRules.MisplacedRepositoryContracts(Fixtures));

    [Fact]
    public void Contract_placement_rule_accepts_a_placed_contract() =>
        Assert.DoesNotContain(
            "SharpId.Application.Abstractions.Persistence.IFixtureRepository",
            SharpIdRules.MisplacedRepositoryContracts(Fixtures));

    [Fact]
    public void Repositories_namespace_rule_detects_a_non_repository() =>
        Assert.Contains("SharpId.Persistence.Repositories.QueryHelper", SharpIdRules.NonRepositoriesInRepositoriesNamespace(Fixtures));

    [Fact]
    public void Repositories_namespace_rule_accepts_a_repository() =>
        Assert.DoesNotContain("SharpId.Persistence.Repositories.FixtureRepository", SharpIdRules.NonRepositoriesInRepositoriesNamespace(Fixtures));
}
