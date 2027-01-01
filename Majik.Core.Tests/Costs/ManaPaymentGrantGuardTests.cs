using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>CR 601.2g, 605.3b. A kind of ability that an effect gives says what a payment can see of it
/// (<see cref="AbilityDef.PaymentSight"/>). The payment search takes one that says nothing as any ability, and under a
/// condition that paying can change it then runs into its limit on a board with many sources.</summary>
[Trait("Category", "Guard")]
public sealed class ManaPaymentGrantGuardTests
{
    // Text only, or bound by the card build: nothing in the record says what the ability does.
    private static readonly string[] SayNothing = ["EntryReplacement", "NamedStatic", "Triggered"];

    [Fact]
    public void EveryKindOfAbilityOutsideTheFramesSaysWhatAPaymentSees() =>
        typeof(AbilityDef).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(AbilityDef)) && !type.IsSubclassOf(typeof(FrameDef)))
            .Where(type => !Says(type)).Select(type => type.Name).Should().BeEquivalentTo(SayNothing,
                "a new kind overrides AbilityDef.PaymentSight, or stands here if nothing in it says what it does");

    // The two places that take a definition's ability and give it: a static ability and a resolving effect.
    [Fact]
    public void EveryKindAnEffectGivesByItsDefinitionSaysWhatAPaymentSees()
    {
        var given = Arms("Majik.Core/Definitions/FrameBuildContext.cs", "var next = added switch")
            .Concat(Arms("Majik.Core/Definitions/Effects/GrantQuotedThisTurn.cs", "bool CanGive("))
            .Distinct().ToArray();

        given.Should().Contain(["TriggeredAbilityDef", "ActivatedAbilityDef", "TapManaDef", "ProtectionGrantDef", "Keyword"]);
        var kinds = typeof(AbilityDef).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(AbilityDef))).ToArray();
        given.Where(name => !Says(kinds.Single(kind => kind.Name == name))).Should().BeEmpty(
            "a kind that is given says what a payment can see of it (AbilityDef.PaymentSight)");
    }

    // Each of these gives a kind the two tests above cover. A new one has to be looked at.
    [Fact]
    public void AbilitiesAreGivenOnlyFromTheseFiles()
    {
        var root = Ratchet.RepoRoot();
        Directory.EnumerateFiles(Path.Combine(root, "Majik.Core"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: Path.GetRelativePath(root, file).Replace('\\', '/'), Text: File.ReadAllText(file)))
            .Where(code => !code.File.Contains("/obj/") && !code.File.Contains("/bin/"))
            .SelectMany(code => Regex.Matches(code.Text, @"\bnew (?:Effects\.)?GrantedAbility\(").Select(_ => code.File))
            .Should().BeEquivalentTo(
                "Majik.Core/Definitions/Effects/GrantQuotedThisTurn.cs",
                "Majik.Core/Definitions/FrameBuildContext.cs",
                "Majik.Core/Definitions/FrameBuildContext.cs",
                "Majik.Core/Definitions/Frames/StaticActivatedAbilityGrant.cs",
                "Majik.Core/Definitions/Frames/StaticTapManaGrant.cs");
    }

    private static bool Says(Type kind) => kind.GetProperty(nameof(AbilityDef.PaymentSight),
        BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType != typeof(AbilityDef);

    // The type named at the start of each arm of the switch that follows the marker.
    private static IEnumerable<string> Arms(string file, string marker)
    {
        var source = File.ReadAllText(Path.Combine(Ratchet.RepoRoot(), file));
        var start = source.IndexOf(marker, StringComparison.Ordinal);
        start.Should().BePositive($"{file} holds the switch after '{marker}'");
        var arms = source[start..source.IndexOf("};", start, StringComparison.Ordinal)];
        return Regex.Matches(arms, @"(?m)^\s+(?:AbilityDef\.)?(\w+Def\b|Keyword\b)[^\n]*?(?:=>|\bwhen\b|$)")
            .Select(match => match.Groups[1].Value);
    }
}
