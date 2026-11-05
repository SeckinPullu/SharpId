using System.Reflection;

namespace SharpId.Architecture.Tests;

public sealed class LayeringTests
{
    private const string Application = "SharpId.Application";
    private const string Persistence = "SharpId.Persistence";
    private const string Infrastructure = "SharpId.Infrastructure";
    private const string Api = "SharpId.Api";
    private const string EntityFramework = "Microsoft.EntityFrameworkCore";
    private const string AspNetCore = "Microsoft.AspNetCore";
    private const string OpenIddict = "OpenIddict";
    private const string RepositoryContracts = "SharpId.Application.Abstractions.Persistence";
    private const string DbContextNamespace = "SharpId.Persistence.Context";
    private const string RepositoriesNamespace = "SharpId.Persistence.Repositories";
    private const string ControllersNamespace = "SharpId.Api.Controllers";

    private static readonly Assembly DomainAssembly = typeof(Domain.AssemblyMarker).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(SharpId.Application.AssemblyMarker).Assembly;
    private static readonly Assembly PersistenceAssembly = typeof(SharpId.Persistence.AssemblyMarker).Assembly;
    private static readonly Assembly PostgreSqlAssembly = typeof(SharpId.Persistence.PostgreSql.AssemblyMarker).Assembly;
    private static readonly Assembly SqlServerAssembly = typeof(SharpId.Persistence.SqlServer.AssemblyMarker).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(SharpId.Infrastructure.AssemblyMarker).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    [Fact]
    public void Domain_depends_on_no_other_layer_or_framework()
    {
        var violations = ArchitectureRule.FindDependencyViolations(
            DomainAssembly, Application, Persistence, Infrastructure, Api, EntityFramework, AspNetCore, OpenIddict);

        Assert.Empty(violations);
    }

    [Fact]
    public void Application_depends_on_domain_only()
    {
        var violations = ArchitectureRule.FindDependencyViolations(
            ApplicationAssembly, Persistence, Infrastructure, Api, EntityFramework, AspNetCore, OpenIddict);

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(PersistenceAssemblies))]
    public void Persistence_is_independent_of_infrastructure_and_api(string assemblyName)
    {
        var violations = ArchitectureRule.FindDependencyViolations(Assembly.Load(assemblyName), Infrastructure, Api);

        Assert.Empty(violations);
    }

    [Fact]
    public void Infrastructure_is_independent_of_persistence_and_api()
    {
        var violations = ArchitectureRule.FindDependencyViolations(
            InfrastructureAssembly, Persistence, Api, EntityFramework);

        Assert.Empty(violations);
    }

    [Fact]
    public void Controllers_reach_data_through_application_services_only()
    {
        var violations = ArchitectureRule.FindDependencyViolationsInNamespace(
            ApiAssembly, ControllersNamespace, Persistence, Infrastructure, EntityFramework, RepositoryContracts);

        Assert.Empty(violations);
    }

    [Fact]
    public void Controllers_live_in_the_controllers_namespace()
    {
        Assert.Empty(ArchitectureRule.FindControllersOutsideNamespace(ApiAssembly, ControllersNamespace));
    }

    [Fact]
    public void DbContext_is_reachable_from_repositories_and_context_namespace_only()
    {
        var violations = ArchitectureRule.FindDependencyViolationsOutsideNamespaces(
            PersistenceAssembly, [RepositoriesNamespace, DbContextNamespace], DbContextNamespace);

        Assert.Empty(violations);
    }

    [Fact]
    public void Layers_above_persistence_cannot_see_the_DbContext()
    {
        Assembly[] assemblies = [DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly];

        var violations = assemblies.SelectMany(
            assembly => ArchitectureRule.FindDependencyViolations(assembly, DbContextNamespace, RepositoriesNamespace));

        Assert.Empty(violations);
    }

    public static TheoryData<string> PersistenceAssemblies =>
        new(PersistenceAssembly.GetName().Name!, PostgreSqlAssembly.GetName().Name!, SqlServerAssembly.GetName().Name!);
}
