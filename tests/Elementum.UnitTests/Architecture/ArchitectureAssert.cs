using NetArchTest.Rules;

namespace Elementum.UnitTests.Architecture;

internal static class ArchitectureAssert
{
    /// <summary>
    /// Checks a rule for the given types. Also fails if there are no such types, e.g. after a namespace was renamed.
    /// Otherwise, the rule would pass without checking anything.
    /// </summary>
    public static void Rule(string description, PredicateList types, Func<PredicateList, ConditionList> rule)
    {
        Assert.True(types.GetTypes().Any(), $"This rule does not apply to any type: {description}");

        var result = rule(types).GetResult();
        Assert.True(result.IsSuccessful, $"{description}. Violations: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }
}
