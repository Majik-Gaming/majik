using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Project 352971238: the triggered family claims a pair of event and instruction only when it is a row pair of
/// the product or in the closed table of the older rule. Nothing is claimed by default.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class TriggerProductClosedTableTests
{
    // Each pair is read by the grammar, and no game of the older rule played it: a type alone is not a proof.
    [Theory]
    [InlineData("When this creature dies, this creature gains flying until end of turn.")]
    [InlineData("When this creature dies, put a +1/+1 counter on this creature.")]
    [InlineData("When this creature dies, this creature can't block this turn.")]
    public void APairNoGamePlayedIsRefused(string line)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _);

        Assert.NotNull(frame);
        Assert.Null(TriggeredLineFamily.ProofOf(frame));
    }

    private const string TableFile = "Majik.Core/CardText/Families/TriggeredLineFamily.cs";

    // A new pair is a row of the product, so the table is compared with main's and only falls.
    [Fact]
    public void TheClosedTableOnlyFalls()
    {
        var pairs = Listed(Ratchet.Working);

        Assert.Equal(TriggeredLineFamily.FrozenPairs.Sum(row => row.Value.Length), pairs.Count);
        Assert.Empty(Ratchet.Rises(TableFile, tree => Listed(tree) is { Count: > 0 } listed ? listed : pairs));
    }

    // "[Event] = [EffectType, ...]," in the source of the tree. A tree from before the table has none.
    private static Dictionary<string, int> Listed(Ratchet.ITree tree) =>
        Row().Matches(tree.Read(TableFile) ?? "").SelectMany(row => row.Groups["effects"].Value.Split(", ")
            .Select(effect => $"{row.Groups["event"].Value} {effect}")).ToDictionary(pair => pair, _ => 1, StringComparer.Ordinal);

    [GeneratedRegex(@"^ +\[(?<event>\w+)\] = \[(?<effects>\w+Type(?:, \w+Type)*)\],\r?$", RegexOptions.Multiline)]
    private static partial Regex Row();

    // The two partitions of the older product shapes are rows now: they keep their ids, which records cite.
    [Fact]
    public void TheTwoOldPartitionsAreRowsOfTheProduct()
    {
        Assert.Equal(["attack-history-exile", "attacker-pump", "attacking-hand-entry", "entry-reselect-attack", "grouped-damage-hand-entry", "marker-counter", "not-put-with-hand-entry", "self-counter-state-exile-life", "self-trigger-creature-token"], TriggerProduct.OwnEventRows.Select(row => row.Id));
        Assert.DoesNotContain(TriggeredLinePartition.All, partition => partition.Id is "marker-counter" or "self-trigger-creature-token");
    }

    // #352971238: a trigger shape that is "event, then instruction" is a row of the product. A partition of its own needs a
    // reviewed reason, a row in ratchet-growth.tsv.
    [Fact]
    public void TheTriggerPartitionsOnlyFall()
    {
        var found = Partitions(Ratchet.Working);

        Assert.Equal(TriggeredLinePartition.All.Length, found.Count);
        Assert.Empty(Ratchet.Rises("trigger-partitions", Partitions));
    }

    private static Dictionary<string, int> Partitions(Ratchet.ITree tree) => tree.Sources(["Majik.Core"], ".cs")
        .SelectMany(source => Partition().Matches(source.Text).Select(match => match.Groups["name"].Value))
        .ToDictionary(name => name, _ => 1, StringComparer.Ordinal);

    [GeneratedRegex(@"\bclass (?<name>\w+)\s*:\s*TriggeredLinePartition\b")]
    private static partial Regex Partition();

    private sealed record UnknownEffect : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context) => ValueTask.CompletedTask;
    }

    public static TheoryData<string> Events() =>
    [
        "When this creature enters, draw a card.",
        "When this creature dies, draw a card.",
        "Whenever this creature attacks, draw a card.",
        "Whenever this creature attacks or blocks, draw a card.",
        "Whenever this creature is dealt damage, draw a card.",
        "Whenever this creature enters or attacks, draw a card.",
        "Whenever this creature deals combat damage to a player, draw a card.",
        "At the beginning of each upkeep, draw a card.",
        "At the beginning of your upkeep, draw a card.",
        "Whenever a creature you control enters, draw a card.",
        "Whenever another creature you control dies, draw a card.",
        "Landfall — Whenever a land you control enters, draw a card.",
        "Whenever you cast a creature spell, draw a card.",
        "Whenever you expend 4, draw a card.",
        "Whenever an opponent draws a card, draw a card.",
    ];

    // The acceptance criterion: an effect in no row is refused with every event.
    [Theory]
    [MemberData(nameof(Events))]
    public void AnUnknownEffectIsRefusedOnEveryEvent(string line)
    {
        var read = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _);

        Assert.NotNull(read);
        Assert.Null(TriggeredLineFamily.ProofOf(new TriggeredAbilityDef(read.When, new UnknownEffect())));
    }
}
