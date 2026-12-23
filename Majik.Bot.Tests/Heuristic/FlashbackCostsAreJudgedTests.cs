using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bot weighs every part of a flashback cost (CR 702.34a), as it weighs the same cost printed any other way:
/// it does not pay its last life (CR 119.4, 704.5a), nor sacrifice more than the spell is worth (CR 701.21a).</summary>
public sealed class FlashbackCostsAreJudgedTests
{
    private static bool Casts(TestGame game, ICard card) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.CastSpell>()
            .Any(cast => ReferenceEquals(cast.Card, card));

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void ItDoesNotPayItsLastLife(int life, bool casts)
    {
        using var game = new TestGame(alice: new(Life: life));
        var card = game.Place(game.Alice, "Crippling Fatigue", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Swamp");
        game.SetTurn(game.Alice);

        Casts(game, card).Should().Be(casts);
    }

    [Theory]
    [InlineData("Serra Angel", "Grizzly Bears", false)]
    [InlineData("Memnite", "Pelakka Wurm", true)]
    public void ItSacrificesThreeCreaturesOnlyForABetterOne(string fodder, string dead, bool casts)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Dread Return", ZoneType.Graveyard);
        game.Place(game.Alice, dead, ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, fodder);
        game.SetTurn(game.Alice);

        Casts(game, card).Should().Be(casts);
    }

    // A land is worth more than one damage, unless that damage wins (CR 704.5a).
    [Theory]
    [InlineData(20, false)]
    [InlineData(1, true)]
    public void ItSacrificesAMountainForTheLastDamageOnly(int life, bool casts)
    {
        using var game = new TestGame(bob: new(Life: life));
        var card = game.Place(game.Alice, "Lava Dart", ZoneType.Graveyard);
        for (var n = 0; n < 2; n++) game.Place(game.Alice, "Mountain");
        game.SetTurn(game.Alice);

        Casts(game, card).Should().Be(casts);
    }
}
