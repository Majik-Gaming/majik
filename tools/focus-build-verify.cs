using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.TestSupport;

// Linked into focused test assemblies only. Inspect the selected classes and the
// methods they actually call before xUnit can discover or run any test.
internal static class FocusedTestSelection
{
#pragma warning disable CA2255 // This initializer is intentionally in a test assembly.
    [ModuleInitializer]
    internal static void Verify()
    {
        var names = Environment.GetEnvironmentVariable("MAJIK_FOCUS_CLASSES")
            ?? throw new InvalidOperationException("Use tools/focus-build.sh to run a focused assembly.");
        var assembly = typeof(FocusedTestSelection).Assembly;
        VerifyXunitRegistrations(assembly);
        foreach (var name in names.Split(';'))
        {
            var type = assembly.GetType(name, throwOnError: true)!;
            if (GuardClasses.WhyNotFocused(type) is { } reason)
                throw new InvalidOperationException($"{name} requires the whole build: {reason}.");
        }
    }
#pragma warning restore CA2255

    private static void VerifyXunitRegistrations(Assembly assembly)
    {
        var assemblyName = assembly.GetName().Name;
        foreach (var attribute in assembly.CustomAttributes.Concat(assembly.DefinedTypes.SelectMany(t => t.CustomAttributes)))
        {
            // xUnit can fall back to its defaults when a named registration is missing.
            if (attribute.AttributeType.FullName is not ("Xunit.TestFrameworkAttribute"
                or "Xunit.TestCaseOrdererAttribute" or "Xunit.TestCollectionOrdererAttribute"
                or "Xunit.Sdk.XunitTestCaseDiscovererAttribute" or "Xunit.Sdk.DataDiscovererAttribute"
                or "Xunit.Sdk.TraitDiscovererAttribute"))
                continue;
            var args = attribute.ConstructorArguments;
            if (args.Count == 2 && args[1].Value as string == assemblyName
                && args[0].Value is string name && assembly.GetType(name) is null)
                throw new InvalidOperationException($"xUnit registration '{name}' requires the whole build.");
        }
    }
}
