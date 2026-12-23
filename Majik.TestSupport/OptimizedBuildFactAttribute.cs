using Xunit;

namespace Majik.TestSupport;

/// <summary>A fact about what the compiled engine does, skipped in a Debug build. There the compiler
/// makes every async method's state machine a class, so a call allocates even when it completes at
/// once, and an allocation figure for such a path says nothing about the engine that ships. CI and
/// tools/test-remote.sh build Release, where the fact always runs: it reads the build configuration,
/// not the engine's compiler settings, so a Release build whose engine is not optimized fails the
/// fact instead of skipping it.</summary>
public sealed class OptimizedBuildFactAttribute : FactAttribute
{
    public OptimizedBuildFactAttribute()
    {
#if DEBUG
        Skip = "Measured only in an optimized build: run it with --configuration Release.";
#endif
    }
}
