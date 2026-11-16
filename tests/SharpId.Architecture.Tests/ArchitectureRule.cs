using System.Reflection;
using NetArchTest.Rules;

namespace SharpId.Architecture.Tests;

/// <summary>Generic queries that return the names of types breaking a rule.</summary>
internal static class ArchitectureRule
{
    public static IReadOnlyList<string> FindDependents(Assembly assembly, params string[] dependencies) =>
        FailingTypes(Types.InAssembly(assembly).Should(), dependencies);

    public static IReadOnlyList<string> FindDependentsInNamespace(
        Assembly assembly, string @namespace, params string[] dependencies) =>
        FailingTypes(Types.InAssembly(assembly).That().ResideInNamespace(@namespace).Should(), dependencies);

    public static IReadOnlyList<string> FindDependentsOutsideNamespaces(
        Assembly assembly, string[] allowedNamespaces, params string[] dependencies) =>
        FindDependents(assembly, dependencies)
            .Where(type => !allowedNamespaces.Any(allowed => type.StartsWith(allowed + ".", StringComparison.Ordinal)))
            .ToList();

    public static IReadOnlyList<string> FindMatchingTypesOutsideNamespace(
        Assembly assembly, Func<Type, bool> predicate, string @namespace) =>
        assembly.GetTypes()
            .Where(predicate)
            .Where(type => type.Namespace != @namespace)
            .Select(type => type.FullName!)
            .ToList();

    public static IReadOnlyList<string> FindMatchingTypesOutsideNamespaceTree(
        Assembly assembly, Func<Type, bool> predicate, string @namespace) =>
        assembly.GetTypes()
            .Where(predicate)
            .Where(type => !IsInNamespaceTree(type, @namespace))
            .Select(type => type.FullName!)
            .ToList();

    public static IReadOnlyList<string> FindMatchingTypesInNamespaceTree(
        Assembly assembly, Func<Type, bool> predicate, string @namespace) =>
        assembly.GetTypes()
            .Where(predicate)
            .Where(type => IsInNamespaceTree(type, @namespace))
            .Select(type => type.FullName!)
            .ToList();

    public static IReadOnlyList<string> FindReferencesOutsideAllowlist(Assembly assembly, params string[] allowed) =>
        assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => !allowed.Any(prefix => name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal)))
            .ToList();

    private static bool IsInNamespaceTree(Type type, string @namespace) =>
        type.Namespace == @namespace || type.Namespace?.StartsWith(@namespace + ".", StringComparison.Ordinal) == true;

    private static IReadOnlyList<string> FailingTypes(Conditions conditions, string[] dependencies) =>
        conditions.NotHaveDependencyOnAny(dependencies).GetResult().FailingTypeNames?.ToList() ?? [];
}
