using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #5830 — "doesn't untap during … next untap step" is data in
/// <c>UntapStepRestrictions</c> that the untap step itself retires, after its
/// untap action (CR 502.3, 611.2b). A card that ended its own restriction on a
/// step event ended it before the untap it covered. So: (a) only the store and
/// the untap step both use the store and watch a step begin; (b) only the static
/// abilities put a restriction with no end of its own. A triggered ability that
/// waits for a step does not watch in this sense: it goes on the stack, which no
/// player can resolve before the untap (CR 502.4).
/// </summary>
[Trait("Category", "Guard")]
public sealed class NextUntapRestrictionGuardTests
{
    /// <summary>The store, and the untap step that asks and retires it.</summary>
    private static readonly string[] OwnTheStep =
        ["Majik.Core/Effects/UntapStepRestrictions.cs", "Majik.Core/Game/TurnDriver.cs"];

    /// <summary>A lock whose duration is "for as long as …", which the store
    /// does not end yet. Zero by Majik-Gaming/majik#5865.</summary>
    private const string Tidebinder = "Majik.Core/CardData/Factories/TidebinderMageFactory.cs";

    private static readonly Regex UsesTheStore = new(@"\bUntapStepRestrictions\s*\.", RegexOptions.Compiled);
    // A subscriber (Subscribe<…>, Action<…>, a typed handler parameter, a type
    // test) or a mention of the untap step itself.
    private static readonly Regex WatchesTheStep = new(
        @"\b(Subscribe|Action)\s*<[\w.\s]*\bStepStartedEvent\s*>|\bStepStartedEvent\s+\w+\s*\)|\b(is|case)\s+StepStartedEvent\b|\bStepStateType\s*\.\s*Untap\b",
        RegexOptions.Compiled);
    private static readonly Regex MarksWithoutAnEnd = new(@"\bMarkPermanentDoesNotUntap\s*\(", RegexOptions.Compiled);

    [Fact]
    public void NoCardEndsAnUntapRestrictionOnAStepEvent()
    {
        var offenders = Sources()
            .Where(s => !OwnTheStep.Contains(s.Path) && UsesTheStore.IsMatch(s.Code) && WatchesTheStep.IsMatch(s.Code))
            .Select(s => s.Path);

        offenders.Should().BeEmpty(
            "call SkipItsControllersNextUntapStep, SkipNextUntapStepOf or TapAndSkipNextUntapStep: the untap step ends those (CR 502.3, 611.2b)");
    }

    [Fact]
    public void OnlyStaticAbilitiesMarkAPermanentWithNoEnd()
    {
        var callers = Sources()
            .Where(s => s.Path != OwnTheStep[0] && MarksWithoutAnEnd.IsMatch(s.Code))
            .Select(s => s.Path)
            .ToList();

        callers.Where(path => !(path.StartsWith("Majik.Core/Effects/", StringComparison.Ordinal)
                && path.EndsWith("StaticEffect.cs", StringComparison.Ordinal)) && path != Tidebinder)
            .Should().BeEmpty("a \"next untap step\" restriction has its own entry points, whose end the untap step owns");
        callers.Should().Contain(Tidebinder, "once it no longer does (#5865), remove its entry here");
    }

    [Fact]
    public void TheScanSeesTheStore() =>
        Sources().Should().Contain(s => s.Path == OwnTheStep[0])
            .And.Contain(s => s.Path == OwnTheStep[1] && UsesTheStore.IsMatch(s.Code) && WatchesTheStep.IsMatch(s.Code));

    /// <summary>Every source file of the engine, without its comment lines.</summary>
    private static IEnumerable<(string Path, string Code)> Sources()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Majik.sln"))) root = root.Parent;
        var repo = root?.FullName ?? throw new InvalidOperationException("Majik.sln not found");
        var engine = Path.Combine(repo, "Majik.Core");
        return Directory.EnumerateFiles(engine, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(repo, file).Replace('\\', '/'), File: file))
            .Where(f => !f.Path.StartsWith("Majik.Core/obj/", StringComparison.Ordinal)
                && !f.Path.StartsWith("Majik.Core/bin/", StringComparison.Ordinal))
            .Select(f => (f.Path, string.Join('\n', File.ReadLines(f.File)
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)))));
    }
}
