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
        foreach (var name in names.Split(';'))
        {
            var type = assembly.GetType(name, throwOnError: true)!;
            if (GuardClasses.WhyNotFocused(type) is { } reason)
                throw new InvalidOperationException($"{name} requires the whole build: {reason}.");
        }
    }
#pragma warning restore CA2255
}
