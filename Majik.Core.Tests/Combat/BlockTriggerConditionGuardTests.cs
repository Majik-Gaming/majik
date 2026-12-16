using FluentAssertions;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// #5011 — the block triggers are shared conditions
/// (<see cref="Majik.Core.Abilities.Triggers"/>): each fires once for what
/// CR 509.3 counts and stamps the firing with the creature it names. A
/// condition a card writes for itself over the block events kept that creature
/// in a slot of its own, or fired once for two.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockTriggerConditionGuardTests
{
    private static readonly string[] BlockEvents =
        ["CreatureBlocksEvent", "BlockersDeclaredEvent", "AttackerBlockedByCreature"];

    // Where the events are declared, raised and turned into conditions.
    private static readonly string[] Homes =
        ["Majik.Core/Abilities/", "Majik.Core/Combat/", "Majik.Core/Domain/DomainEvents/"];

    [Fact]
    public void OnlyTheSharedConditionsListenForABlock()
    {
        var tree = Ratchet.Working;
        var listening = BlockEvents
            .SelectMany(name => tree.FilesContaining("Majik.Core", ".cs", name))
            .Distinct()
            .Where(path => !Homes.Any(home => path.StartsWith(home, StringComparison.Ordinal)))
            .Where(path => NamesInCode(tree.Read(path)!))
            .ToList();

        listening.Should().BeEmpty(
            "a card binds one of the Triggers conditions (CR 509.3a-d) instead of listening to a block event");
    }

    [Fact]
    public void ACommentOrAStringIsNotAListener()
    {
        NamesInCode("/// <see cref=\"BlockersDeclaredEvent\"/>\nclass Zz { string S = \"CreatureBlocksEvent\"; }")
            .Should().BeFalse();
        NamesInCode("class Zz { object C = new EventTriggerCondition<CreatureBlocksEvent>((e, _) => true); }")
            .Should().BeTrue();
    }

    private static bool NamesInCode(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(node => BlockEvents.Contains(node.Identifier.ValueText));
}
