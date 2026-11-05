using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using NetArchTest.Rules;

namespace SharpId.Architecture.Tests;

/// <summary>Finds types that break a dependency or placement rule.</summary>
internal static class ArchitectureRule
{
    public static IReadOnlyList<string> FindDependencyViolations(Assembly assembly, params string[] forbidden) =>
        Check(Types.InAssembly(assembly).Should(), forbidden);

    public static IReadOnlyList<string> FindDependencyViolationsInNamespace(
        Assembly assembly, string @namespace, params string[] forbidden) =>
        Check(Types.InAssembly(assembly).That().ResideInNamespace(@namespace).Should(), forbidden);

    public static IReadOnlyList<string> FindDependencyViolationsOutsideNamespaces(
        Assembly assembly, string[] allowedNamespaces, params string[] forbidden)
    {
        var result = Types.InAssembly(assembly)
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult();

        return (result.FailingTypeNames ?? [])
            .Where(type => !allowedNamespaces.Any(allowed => type.StartsWith(allowed + ".", StringComparison.Ordinal)))
            .ToList();
    }

    public static IReadOnlyList<string> FindControllersOutsideNamespace(Assembly assembly, string @namespace) =>
        assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .Where(type => type.Namespace != @namespace)
            .Select(type => type.FullName!)
            .ToList();

    private static IReadOnlyList<string> Check(Conditions conditions, string[] forbidden) =>
        conditions.NotHaveDependencyOnAny(forbidden).GetResult().FailingTypeNames?.ToList() ?? [];
}
