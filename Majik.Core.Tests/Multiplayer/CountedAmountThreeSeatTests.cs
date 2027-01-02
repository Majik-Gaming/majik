using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CountedAmountThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Explosive Prodigy", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Shimmercreep", 2, OpponentWordings.EachOpponent)]
    public async Task VividCanHitTheLastSeatsCreatureAndDrainAllThreeOpponents()
    {
        using var game = Table();
        var you = game.Alice;
        var other = game.Place(game.Bob, "Wall of Stone");
        var far = (Permanent)game.Place(game.Players[^1], "Wall of Stone");
        var ally = game.Place(you, "Grizzly Bears");
        game.Script(you).OtherTargets = request =>
        {
            Assert.True(request.LegalCandidates.ToHashSet().SetEquals([other, far]));
            return [far];
        };
        await game.EnterAsync(you, "Explosive Prodigy");
        game.Leave(ally, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(1, far.MarkedDamage);
        Assert.Equal(0, ((Permanent)other).MarkedDamage);

        await game.EnterAsync(you, "Shimmercreep");
        await game.ResolveAsync();
        Assert.Equal(22, you.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(18, player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Bishop of the Bloodstained", 1, OpponentWordings.TargetOpponent)]
    [ThreeSeatProof("Jaws of Defeat", 1, OpponentWordings.TargetOpponent)]
    public async Task TheBishopAndTheJawsCanChooseDifferentOpponents()
    {
        using var game = Table();
        var you = game.Alice;
        var far = game.Players[^1];
        Choose(game, far);
        await game.EnterAsync(you, "Bishop of the Bloodstained");
        game.Place(you, "Child of Night");
        await game.ResolveAsync();
        Assert.Equal([20, 20, 20, 18], game.Players.Select(player => player.LifeTotal));

        game.Place(you, "Jaws of Defeat");
        Choose(game, game.Bob);
        await game.EnterAsync(you, "Ornithopter");
        await game.ResolveAsync();
        Assert.Equal([20, 18, 20, 18], game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Marionette Master", 2, OpponentWordings.TargetOpponent)]
    [ThreeSeatProof("Rapacious Guest", 4, OpponentWordings.TargetOpponent)]
    public async Task ADepartingArtifactOrGuestHarmsOnlyTheChosenOpponent()
    {
        using var game = Table();
        var you = game.Alice;
        var far = game.Players[^1];
        game.Place(you, "Marionette Master");
        var artifact = game.Place(you, "Sol Ring");
        Choose(game, far);
        game.Leave(artifact, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal([20, 20, 20, 19], game.Players.Select(player => player.LifeTotal));

        var guest = game.Place(you, "Rapacious Guest");
        Choose(game, game.Carol);
        game.Leave(guest, ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal([20, 20, 18, 19], game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Ishkanah, Grafwidow", 3, OpponentWordings.TargetOpponent)]
    [ThreeSeatProof("Shepherd of Rot", 1, OpponentWordings.EachPlayer)]
    public async Task IshkanahNamesOneOpponentWhileTheShepherdDrainsAllPlayers()
    {
        using var game = Table();
        var you = game.Alice;
        var far = game.Players[^1];
        var spider = game.Place(you, "Ishkanah, Grafwidow");
        game.Place(far, "Giant Spider");
        game.AddMana(you, "6B");
        Choose(game, far);
        Assert.True(await game.ActivateAsync(you, Assert.Single(spider.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal([20, 20, 20, 19], game.Players.Select(player => player.LifeTotal));

        var shepherd = (Permanent)game.Place(you, "Shepherd of Rot");
        shepherd.ClearSummoningSickness();
        game.Place(game.Bob, "Walking Corpse");
        game.Place(far, "Walking Corpse");
        Assert.True(await game.ActivateAsync(you, Assert.Single(shepherd.Abilities.OfType<IActivatedAbility>())));
        game.Leave(shepherd, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal([18, 18, 18, 17], game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("The Frightful Four", 2, OpponentWordings.AnOpponent)]
    public async Task TheFirstNoncreatureSpellIsTrackedForEachOpponentInTheSameTurn()
    {
        using var game = Table();
        var you = game.Alice;
        var far = game.Players[^1];
        game.Place(you, "The Frightful Four");
        foreach (var caster in new[] { you, game.Bob, game.Bob, far })
        {
            var shock = game.Place(caster, "Shock", ZoneType.Hand);
            game.AddMana(caster, "R");
            Assert.True(await game.CastAsync(caster, shock, game.Carol));
            await game.ResolveAsync();
        }
        Assert.Equal([20, 19, 12, 19], game.Players.Select(player => player.LifeTotal));
    }

    private static TestGame Table() => new(carol: new(), dave: new());

    private static void Choose(TestGame game, Player selected) =>
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.True(request.LegalCandidates.ToHashSet().SetEquals(game.Players.Skip(1).Cast<object>()));
            return [selected];
        };
}
