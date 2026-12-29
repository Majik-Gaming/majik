using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class UntapSourceThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Blisterspit Gremlin", 1, OpponentWordings.EachOpponent)]
    [ThreeSeatCase("Brimstone Trebuchet", 2, OpponentWordings.EachOpponent)]
    [ThreeSeatCase("Lightning-Rig Crew", 1, OpponentWordings.EachOpponent)]
    [ThreeSeatCase("Lobber Crew", 2, OpponentWordings.EachOpponent)]
    [ThreeSeatCase("Tal Shiar Analyst", 1, OpponentWordings.EachOpponent)]
    [ThreeSeatCase("Unruly Catapult", 2, OpponentWordings.EachOpponent)]
    public async Task TheTapAbilityDamagesBothOpponents(string name)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.AddMana(game.Alice, "{1}");

        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();

        Assert.True(source.IsTapped);
        Assert.Equal([20, 19, 19], game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Kindlespark Duo", 1, OpponentWordings.TargetOpponent)]
    public async Task KindlesparkDuoCanDamageEitherOpponent()
    {
        foreach (var thirdSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var source = (Permanent)game.Place(game.Alice, "Kindlespark Duo");
            source.ClearSummoningSickness();
            var opponent = thirdSeat ? game.Carol : game.Bob;

            Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), opponent));
            await game.ResolveAsync();

            Assert.True(source.IsTapped);
            Assert.Equal(thirdSeat ? [20, 20, 19] : new[] { 20, 19, 20 }, game.Players.Select(player => player.LifeTotal));
        }
    }

    [Fact]
    [ThreeSeatProof("Mage-Ring Responder", 3, OpponentWordings.DefendingPlayer)]
    public async Task MageRingResponderTargetsTheOpponentItAttacks()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, "Mage-Ring Responder");
        var second = game.Place(game.Bob, "Grizzly Bears");
        var third = game.Place(game.Carol, "Grizzly Bears");
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Carol)]));
        game.Script(game.Alice).QueueTargets([third]);

        await game.RunTurnAsync(game.Alice);

        Assert.Same(third, Assert.Single(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates));
        Assert.True(second.IsPresentOnBattlefield);
        Assert.Equal(Majik.Core.Zones.ZoneType.Graveyard, third.Zone);
    }
}
