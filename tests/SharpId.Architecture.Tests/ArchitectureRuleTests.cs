using System.Reflection;

namespace SharpId.Architecture.Tests;

public sealed class ArchitectureRuleTests
{
    private const string Fixtures = "SharpId.Architecture.Tests.Fixtures";
    private const string Forbidden = Fixtures + ".Forbidden";
    private const string Controllers = Fixtures + ".Controllers";
    private const string ViolatingController = Controllers + ".ControllerUsingForbiddenRepository";
    private const string CleanNamespace = Fixtures + ".Clean";

    private static readonly Assembly Assembly = typeof(ArchitectureRuleTests).Assembly;

    [Fact]
    public void Dependency_rule_detects_usage_inside_a_method_body()
    {
        var violations = ArchitectureRule.FindDependencyViolations(Assembly, Forbidden);

        Assert.Contains(ViolatingController, violations);
    }

    [Fact]
    public void Namespace_rule_detects_violations_inside_the_namespace()
    {
        var violations = ArchitectureRule.FindDependencyViolationsInNamespace(Assembly, Controllers, Forbidden);

        Assert.Equal([ViolatingController], violations);
    }

    [Fact]
    public void Namespace_rule_ignores_other_namespaces()
    {
        var violations = ArchitectureRule.FindDependencyViolationsInNamespace(Assembly, CleanNamespace, Forbidden);

        Assert.Empty(violations);
    }

    [Fact]
    public void Outside_namespaces_rule_reports_types_outside_the_allowed_list()
    {
        var violations = ArchitectureRule.FindDependencyViolationsOutsideNamespaces(
            Assembly, [CleanNamespace], Forbidden);

        Assert.Contains(ViolatingController, violations);
    }

    [Fact]
    public void Outside_namespaces_rule_accepts_types_in_the_allowed_list()
    {
        var violations = ArchitectureRule.FindDependencyViolationsOutsideNamespaces(
            Assembly, [Controllers, Forbidden], Forbidden);

        Assert.DoesNotContain(ViolatingController, violations);
    }

    [Fact]
    public void Controller_placement_rule_detects_controllers_in_the_wrong_namespace()
    {
        var violations = ArchitectureRule.FindControllersOutsideNamespace(Assembly, "SharpId.Api.Controllers");

        Assert.Contains(ViolatingController, violations);
    }

    [Fact]
    public void Controller_placement_rule_accepts_controllers_in_the_right_namespace()
    {
        Assert.Empty(ArchitectureRule.FindControllersOutsideNamespace(Assembly, Controllers));
    }
}
