using System.Reflection;
using Mono.Cecil;

namespace Elementum.UnitTests.Architecture;

/// <summary>
/// Detects code that reads the system clock directly or waits without a <see cref="TimeProvider"/>.
/// Such code cannot be tested with a fake clock. The compiled code is checked, including async methods.
/// </summary>
internal static class ClockAccessRules
{
    public static IReadOnlyList<string> DirectClockAccesses(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return module.GetTypes()
            .Where(type => !IsAddedByCoverageTool(type))
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody
                             && method.Body.Instructions.Any(i => i.Operand is MethodReference called && IsDirectAccess(called)))
            .Select(method => method.FullName)
            .ToList();
    }

    /// <summary>With <c>--collect:"XPlat Code Coverage"</c>, e.g. in the CI, Coverlet adds its own class to every assembly.</summary>
    private static bool IsAddedByCoverageTool(TypeDefinition type) =>
        type.FullName.StartsWith("Coverlet.", StringComparison.Ordinal);

    private static bool IsDirectAccess(MethodReference method) =>
        method.DeclaringType.FullName switch
        {
            "System.DateTime" or "System.DateTimeOffset" => method.Name is "get_Now" or "get_UtcNow" or "get_Today",
            "System.Threading.Tasks.Task" => method.Name == nameof(Task.Delay)
                                             && method.Parameters.All(p => p.ParameterType.FullName != typeof(TimeProvider).FullName),
            _ => false
        };
}
