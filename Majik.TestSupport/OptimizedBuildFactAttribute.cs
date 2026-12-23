using System.Diagnostics;
using System.Reflection;
using Xunit;

namespace Majik.TestSupport;

/// <summary>A fact about what the compiled engine does, skipped where the engine was built without
/// the compiler's optimizations (Debug). There the compiler makes every async method's state
/// machine a class, so a call allocates even when it completes at once, and an allocation figure
/// for such a path says nothing about the engine that ships. CI and tools/test-remote.sh build
/// Release, where the fact runs.</summary>
public sealed class OptimizedBuildFactAttribute : FactAttribute
{
    public OptimizedBuildFactAttribute()
    {
        if (typeof(Majik.Core.Decisions.DecisionChannel).Assembly
            .GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true)
            Skip = "Measured only in an optimized build: run it with --configuration Release.";
    }
}
