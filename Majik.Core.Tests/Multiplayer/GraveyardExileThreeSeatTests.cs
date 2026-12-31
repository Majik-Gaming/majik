using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GraveyardExileThreeSeatTests
{
    public enum Event { Entry, Attack, Death }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Disposal Mummy", 1, OpponentWordings.AnOpponent, Event.Entry)]
    [ThreeSeatCase("Disruptor Wanderglyph", 1, OpponentWordings.AnOpponent, Event.Attack)]
    [ThreeSeatCase("Leonin of the Lost Pride", 1, OpponentWordings.AnOpponent, Event.Death)]
    [ThreeSeatCase("Ruin Rat", 2, OpponentWordings.AnOpponent, Event.Death)]
    [ThreeSeatCase("Scavenging Harpy", 2, OpponentWordings.AnOpponent, Event.Entry)]
    public async Task EitherOpponentCanSupplyTheTarget(string name, Event trigger)
    {
        foreach (var chooseBob in new[] { true, false })
        {
            using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new());
            var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
            var bobs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
            var carols = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
            game.Script(game.Alice).QueueTargets([chooseBob ? bobs : carols]);

            switch (trigger)
            {
                case Event.Entry:
                    game.Enter(game.Alice, name);
                    await game.ResolveAsync();
                    break;
                case Event.Death:
                    game.Leave(game.Place(game.Alice, name), ZoneType.Graveyard);
                    await game.ResolveAsync();
                    break;
                case Event.Attack:
                    var attacker = (Permanent)game.Place(game.Alice, name);
                    attacker.ClearSummoningSickness();
                    game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
                    await game.RunTurnAsync(game.Alice);
                    break;
            }

            Assert.Equal([bobs, carols], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
            Assert.Equal(ZoneType.Graveyard, mine.Zone);
            Assert.Equal(chooseBob ? ZoneType.Exile : ZoneType.Graveyard, bobs.Zone);
            Assert.Equal(chooseBob ? ZoneType.Graveyard : ZoneType.Exile, carols.Zone);
        }
    }

    [Fact]
    [ThreeSeatProof("Graven Abomination", 1, OpponentWordings.DefendingPlayer)]
    public async Task OnlyTheDefendingPlayersGraveyardIsOffered()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new());
        var attacker = (Permanent)game.Place(game.Alice, "Graven Abomination");
        var bobs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var carols = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Carol)]));
        game.Script(game.Alice).QueueTargets([carols]);

        await game.RunTurnAsync(game.Alice);

        Assert.Same(carols, Assert.Single(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates));
        Assert.Equal(ZoneType.Graveyard, bobs.Zone);
        Assert.Equal(ZoneType.Exile, carols.Zone);
    }
}
