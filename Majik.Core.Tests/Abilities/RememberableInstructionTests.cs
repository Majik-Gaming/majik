using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>Which "you may" questions (CR 603.5) a player may answer once for every time.</summary>
public class RememberableInstructionTests
{
    private static bool Rememberable(string name, string line) => OptionalTriggerBinder.PromptFor(name, line).Rememberable;

    [Theory]
    [InlineData("Kor Firewalker", "Whenever a player casts a red spell, you may gain 1 life.")]
    [InlineData("A", "Whenever a creature enters, you may draw a card.")]
    [InlineData("A", "At the beginning of your upkeep, you may draw two cards.")]
    [InlineData("A", "Whenever you cast a spell, you may put a +1/+1 counter on this creature.")]
    [InlineData("Ascension", "Whenever you gain life, you may put a quest counter on Ascension.")]
    [InlineData("A", "Whenever this creature attacks, you may untap this creature.")]
    [InlineData("A", "Whenever a creature dies, you may mill two cards.")]
    [InlineData("A", "Whenever you cast a spell, you may create a 1/1 green Saproling creature token.")]
    [InlineData("A", "Whenever you cast a spell, you may create a Treasure token.")]
    [InlineData("A", "Whenever a creature dies, you may have each opponent lose 1 life.")]
    [InlineData("A", "Whenever a creature dies, you may return this card from your graveyard to your hand.")]
    [InlineData("A", "Whenever a creature enters, you may gain 1 life. (Reminder text.)")]
    public void AChoiceThatMeansTheSameEveryTime_MayBeRemembered(string name, string line) =>
        Rememberable(name, line).Should().BeTrue();

    [Theory]
    [InlineData("When this creature enters, you may search your library for a basic land card.")]
    [InlineData("Whenever this creature attacks, you may sacrifice another creature.")]
    [InlineData("At the beginning of your upkeep, you may discard a card.")]
    [InlineData("Whenever a creature enters, you may draw a card. If you do, discard a card.")]
    [InlineData("Whenever a creature enters, you may put a +1/+1 counter on it.")]
    [InlineData("Whenever a creature enters, you may put a +1/+1 counter on that creature.")]
    [InlineData("Whenever a creature enters, you may gain that much life.")]
    [InlineData("Whenever a creature enters, you may draw X cards.")]
    [InlineData("Whenever a creature enters, you may draw cards equal to its power.")]
    [InlineData("Whenever a creature enters, you may tap target creature.")]
    [InlineData("Whenever a player casts a spell, you may have that player lose 2 life.")]
    [InlineData("Whenever a creature enters, you may create a token that's a copy of it.")]
    public void AnyOtherQuestion_IsAskedEveryTime(string line) => Rememberable("A", line).Should().BeFalse();
}
