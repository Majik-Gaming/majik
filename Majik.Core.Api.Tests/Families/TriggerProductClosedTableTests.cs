using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Project 352971238: the triggered family claims a pair of event and instruction only when it is a row pair of
/// the product or in the closed table of the older rule. Nothing is claimed by default.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TriggerProductClosedTableTests
{
    // Each pair is read by the grammar, and no game of the older rule played it: a type alone is not a proof.
    [Theory]
    [InlineData("When this creature dies, draw two cards.")]
    [InlineData("When this creature dies, this creature gains flying until end of turn.")]
    [InlineData("When this creature enters, you gain 3 life.")]
    [InlineData("Whenever this creature enters or attacks, draw two cards.")]
    [InlineData("Whenever this creature enters or attacks, you gain 2 life.")]
    [InlineData("At the beginning of your upkeep, this creature can't block this turn.")]
    public void APairNoGamePlayedIsRefused(string line)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _);

        Assert.NotNull(frame);
        Assert.Null(TriggeredLineFamily.ProofOf(frame));
    }

    private sealed record UnknownEffect : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context) => ValueTask.CompletedTask;
    }

    public static TheoryData<string> Events() =>
    [
        "When this creature enters, draw a card.",
        "When this creature dies, draw a card.",
        "Whenever this creature attacks, draw a card.",
        "Whenever this creature enters or attacks, draw a card.",
        "Whenever this creature deals combat damage to a player, draw a card.",
        "At the beginning of your upkeep, draw a card.",
        "Whenever a creature you control enters, draw a card.",
        "Whenever another creature you control dies, draw a card.",
        "Landfall — Whenever a land you control enters, draw a card.",
        "Whenever you cast a creature spell, draw a card.",
        "Whenever you expend 4, draw a card.",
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
