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
