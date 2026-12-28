using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TargetedFightThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Triangle of War", 1, OpponentWordings.AnOpponent)]
    public async Task TheSacrificedArtifactStillMakesTheChosenCreaturesFight()
    {
        using var game = new TestGame(carol: new());
        var (mine, first, second) = SetBoard(game);
        var source = (Permanent)game.Place(game.Alice, "Triangle of War");
        var ability = Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "2");

        Assert.True(await game.ActivateAsync(game.Alice, ability, mine, second));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        await CheckFight(game, mine, first, second);
    }

    [Fact]
    [ThreeSeatProof("Yoshimaru, Scrappy Stray", 1, OpponentWordings.AnOpponent)]
    public async Task TheEntryOffersEitherOpponentAndExcludesTheEnteringCreature()
    {
        using var game = new TestGame(carol: new());
        var (mine, first, second) = SetBoard(game);
        game.Script(game.Alice).QueueTargets([mine]);
        game.Script(game.Alice).QueueTargets([second]);
        await game.EnterAsync(game.Alice, "Yoshimaru, Scrappy Stray");

        await CheckFight(game, mine, first, second);
    }

    private static (Permanent Mine, Card First, Card Second) SetBoard(TestGame game) =>
        ((Permanent)game.Place(game.Alice, "Craw Wurm"), game.Place(game.Bob, "Grizzly Bears"),
            game.Place(game.Carol, "Grizzly Bears"));

    private static async Task CheckFight(TestGame game, Permanent mine, Card first, Card second)
    {
        await game.ResolveAsync();
        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            request => Assert.Same(mine, Assert.Single(request.LegalCandidates)),
            request => Assert.True(new HashSet<object> { first, second }.SetEquals(request.LegalCandidates)));
        Assert.Equal(2, mine.MarkedDamage);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }
}
