using System.Reflection;
using Microsoft.AspNetCore.Mvc;

namespace SharpId.Architecture.Tests;

/// <summary>SharpId's architecture rules, each returning the types or references that break it.</summary>
internal static class SharpIdRules
{
    private const string Persistence = "SharpId.Persistence";
    private const string Infrastructure = "SharpId.Infrastructure";
    private const string Api = "SharpId.Api";
    private const string Domain = "SharpId.Domain";
    private const string EntityFramework = "Microsoft.EntityFrameworkCore";
    private const string DbContextBaseType = "Microsoft.EntityFrameworkCore.DbContext";
    private const string OpenIddict = "OpenIddict";
    private const string OpenIddictEfStores = "OpenIddict.EntityFrameworkCore";
    private const string RepositoryContracts = "SharpId.Application.Abstractions.Persistence";
    private const string ContextNamespace = "SharpId.Persistence.Context";
    private const string DbContextType = "SharpId.Persistence.Context.SharpIdDbContext";
    private const string RepositoriesNamespace = "SharpId.Persistence.Repositories";
    private const string ControllersNamespace = "SharpId.Api.Controllers";
    private const string AdminControllersNamespace = "SharpId.Api.Controllers.Admin";
    private const string AdminControllerBaseType = "SharpId.Api.Controllers.Admin.AdminControllerBase";
    private const string SecurityAbstractions = "SharpId.Application.Abstractions.Security";
    private const string FieldEncryptorType = "SharpId.Application.Abstractions.Security.IFieldEncryptor";
    private const string AspNetCoreIdentity = "Microsoft.AspNetCore.Identity";
    private const string CachingNamespace = "SharpId.Infrastructure.Caching";
    private const string DistributedCaching = "Microsoft.Extensions.Caching";
    private const string Redis = "StackExchange.Redis";
    private const string EmailNamespace = "SharpId.Infrastructure.Email";
    private const string MailKit = "MailKit";
    private const string MimeKit = "MimeKit";
    private const string QrCoder = "QRCoder";
    private const string ClientMetadataNamespace = "SharpId.Infrastructure.ClientMetadata";
    private const string HttpClients = "System.Net.Http";
    private const string ApplicationNamespace = "SharpId.Application";
    private const string ApplicationAbstractions = "SharpId.Application.Abstractions";

    public static IReadOnlyList<string> DisallowedDomainReferences(Assembly domain) =>
        ArchitectureRule.FindReferencesOutsideAllowlist(domain, "System");

    public static IReadOnlyList<string> DisallowedApplicationReferences(Assembly application) =>
        ArchitectureRule.FindReferencesOutsideAllowlist(
            application,
            "System",
            Domain,
            "Mapster",
            "FluentValidation",
            "Microsoft.Extensions.DependencyInjection.Abstractions",
            "Microsoft.Extensions.Logging.Abstractions");

    public static IReadOnlyList<string> PersistenceDependencyViolations(Assembly persistence) =>
        ArchitectureRule.FindDependents(persistence, Infrastructure, Api);

    public static IReadOnlyList<string> InfrastructureDependencyViolations(Assembly infrastructure) =>
        ArchitectureRule.FindDependents(infrastructure, Persistence, Api, EntityFramework);

    public static IReadOnlyList<string> ControllerDependencyViolations(Assembly api) =>
        ArchitectureRule.FindDependentsInNamespace(
            api, ControllersNamespace, Persistence, Infrastructure, Domain, EntityFramework, RepositoryContracts);

    public static IReadOnlyList<string> MisplacedControllers(Assembly api) =>
        ArchitectureRule.FindMatchingTypesOutsideNamespaceTree(api, IsController, ControllersNamespace);

    /// <summary>Admin controllers inherit the Admin API's route prefix and bearer policy, so none can forget them.</summary>
    public static IReadOnlyList<string> AdminControllersWithoutAdminBase(Assembly api) =>
        ArchitectureRule.FindMatchingTypesInNamespaceTree(
            api, type => IsController(type) && !DerivesFrom(type, AdminControllerBaseType), AdminControllersNamespace);

    public static IReadOnlyList<string> DbContextUsersInPersistence(Assembly persistence) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(
            persistence, [RepositoriesNamespace, ContextNamespace], DbContextType);

    public static IReadOnlyList<string> DbContextUsersInProvider(Assembly provider, string providerNamespace) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(provider, [providerNamespace + ".Migrations"], DbContextType);

    public static IReadOnlyList<string> PersistenceInternalsUsers(Assembly layer) =>
        ArchitectureRule.FindDependents(layer, DbContextType, RepositoriesNamespace, EntityFramework);

    public static IReadOnlyList<string> OpenIddictEfStoreUsers(Assembly layer) =>
        ArchitectureRule.FindDependents(layer, OpenIddictEfStores);

    public static IReadOnlyList<string> OpenIddictUsers(Assembly layer) =>
        ArchitectureRule.FindDependents(layer, OpenIddict);

    public static IReadOnlyList<string> FieldEncryptorUsers(Assembly layer) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(layer, [SecurityAbstractions], FieldEncryptorType);

    public static IReadOnlyList<string> AspNetCoreIdentityUsers(Assembly layer) =>
        ArchitectureRule.FindDependents(layer, AspNetCoreIdentity);

    /// <summary>Everything else caches through ICacheService, which keeps the fallback and the key versioning in one place.</summary>
    public static IReadOnlyList<string> DistributedCacheUsers(Assembly layer) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(layer, [CachingNamespace], DistributedCaching, Redis);

    /// <summary>Everything else sends email through IEmailSender, so the queue and its logging rules stay in one place.</summary>
    public static IReadOnlyList<string> MailKitUsers(Assembly layer) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(layer, [EmailNamespace], MailKit, MimeKit);

    /// <summary>Everything else renders QR codes through IQrCodeRenderer, so the library stays swappable behind it.</summary>
    public static IReadOnlyList<string> QrCoderUsers(Assembly layer) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(layer, [Infrastructure], QrCoder);

    /// <summary>Outbound HTTP stays behind IClientMetadataFetcher, whose connections are checked against internal addresses.</summary>
    public static IReadOnlyList<string> HttpClientUsers(Assembly layer) =>
        ArchitectureRule.FindDependentsOutsideNamespaces(layer, [ClientMetadataNamespace], HttpClients);

    /// <summary>Outer layers implement only the abstractions Application declares for them, such as IEmailSender.</summary>
    public static IReadOnlyList<string> ImplementationsOfApplicationTypesOutsideAbstractions(Assembly layer) =>
        layer.GetTypes()
            .Where(type => !type.IsInterface
                && type.GetInterfaces().Any(contract => IsInNamespaceTree(contract, ApplicationNamespace)
                    && !IsInNamespaceTree(contract, ApplicationAbstractions)))
            .Select(type => type.FullName!)
            .ToList();

    public static IReadOnlyList<string> MisplacedDbContexts(Assembly assembly) =>
        ArchitectureRule.FindMatchingTypesOutsideNamespace(assembly, DerivesFromDbContext, ContextNamespace);

    public static IReadOnlyList<string> MisplacedRepositoryContracts(Assembly application) =>
        ArchitectureRule.FindMatchingTypesOutsideNamespace(application, IsRepositoryContract, RepositoryContracts);

    public static IReadOnlyList<string> NonRepositoriesInRepositoriesNamespace(Assembly persistence) =>
        persistence.GetTypes()
            .Where(type => type.Namespace == RepositoriesNamespace && !type.IsNested)
            .Where(type => !NameWithoutArity(type).EndsWith("Repository", StringComparison.Ordinal))
            .Select(type => type.FullName!)
            .ToList();

    private static bool DerivesFromDbContext(Type type) => DerivesFrom(type, DbContextBaseType);

    private static bool IsController(Type type) => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract;

    private static bool DerivesFrom(Type type, string baseTypeName)
    {
        for (var baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (baseType.FullName == baseTypeName)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRepositoryContract(Type type) =>
        type.IsInterface
        && (type.Name == "IUnitOfWork" || NameWithoutArity(type).EndsWith("Repository", StringComparison.Ordinal));

    private static string NameWithoutArity(Type type) => type.Name.Split('`')[0];

    private static bool IsInNamespaceTree(Type type, string @namespace) =>
        type.Namespace == @namespace || type.Namespace?.StartsWith(@namespace + ".", StringComparison.Ordinal) == true;
}
