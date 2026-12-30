using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

[OwnCardRows("A revealed hand is shown in full even where the printed filter finds no card.")]
public sealed class RevealedHandFilterRefusalsInAGameTests
{
    // CR 709.4b, 202.3b, 202.3e, 205.2b, 712.8a, 715.4: a card in a hand has both halves' mana value, X is 0, a missing mana
    // cost is 0, every one of its card types counts, and only its front face or its creature half is there.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Inquisition of Kozilek", "B", "Fire // Ice", false)]
    [InlineData("Appetite for Brains", "B", "Fire // Ice", true)]
    [InlineData("Inquisition of Kozilek", "B", "Fireball", true)]
    [InlineData("Inquisition of Kozilek", "B", "Ancestral Vision", true)]
    [InlineData("Appetite for Brains", "B", "Ancestral Vision", false)]
    [InlineData("Thoughtseize", "B", "Darksteel Citadel", false)]
    [InlineData("Divest", "B", "Darksteel Citadel", true)]
    [InlineData("Duress", "B", "Dryad Arbor", false)]
    [InlineData("Ostracize", "B", "Dryad Arbor", true)]
    [InlineData("Thoughtseize", "B", "Malakir Rebirth // Malakir Mire", true)]
    [InlineData("Duress", "B", "Bonecrusher Giant // Stomp", false)]
    public async Task TheFilterReadsTheCardAsItIsInAHand(string name, string mana, string held, bool taken)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var card = game.Place(game.Bob, held, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        (card.Zone != ZoneType.Hand).Should().Be(taken);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Duress", "B", "Grizzly Bears", "Island")]
    [InlineData("Inquisition of Kozilek", "B", "Hill Giant", "Island")]
    [InlineData("Despise", "B", "Lightning Bolt", "Island")]
    [InlineData("Divest", "B", "Oblivion Ring", "Island")]
    [InlineData("Harsh Scrutiny", "B", "Lightning Bolt", "Island")]
    [InlineData("Distress", "BB", "Forest", "Island")]
    public async Task EveryUnqualifiedCardStaysInTheRevealedHand(string name, string mana, string first, string second)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var one = game.Place(game.Bob, first, ZoneType.Hand);
        var two = game.Place(game.Bob, second, ZoneType.Hand);
        var top = game.Place(game.Alice, "Mountain", ZoneType.Library);
        var next = game.Place(game.Alice, "Swamp", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var life = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision([top], []));

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().BeEquivalentTo([one, two]);
        reveals.Where(e => e.From == ZoneType.Hand && e.Viewers is null).Select(e => e.Card)
            .Should().BeEquivalentTo([one, two]);
        discards.Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(life);
        game.Alice.Zones.Library.CardsView[0].Should().BeSameAs(name == "Harsh Scrutiny" ? next : top);
    }
}
