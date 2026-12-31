using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ModalLandTriggersThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Elven Raft-Steerer", 1, OpponentWordings.AnOpponent, 1)]
    public async Task TheTapModeCanChooseEitherOpponentButTapsOnlyTheChosenCreature()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var source = game.Place(you, "Elven Raft-Steerer");
        var own = game.Place(you, "Hill Giant");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol!, "Grizzly Bears");
        var script = game.Script(you);
        script.QueueMode(0);
        script.QueueTargetChoice(request =>
        {
            // CR 700.2c: only the selected mode contributes its target candidates.
            Assert.Contains(first, request.LegalCandidates);
            Assert.Contains(second, request.LegalCandidates);
            Assert.DoesNotContain(own, request.LegalCandidates);
            Assert.DoesNotContain(source, request.LegalCandidates);
            return [second];
        });
        await game.EnterAsync(you, "Forest");
        await game.ResolveAsync();

        Assert.True(second.IsTapped);
        Assert.False(first.IsTapped);
    }

    [Fact]
    [ThreeSeatProof("Quark's Bar", 2, OpponentWordings.EachOpponent, 1)]
    public async Task TheUntappedEntryDealsDamageToBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        game.Place(you, "Forest");
        game.Place(you, "Island");
        game.Script(you).QueueMode(0);
        var damage = game.Record<DamageDealtEvent>();
        var land = (Permanent)await game.EnterAsync(you, "Quark's Bar");
        await game.ResolveAsync();

        Assert.False(land.IsTapped);
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol!.LifeTotal);
        Assert.Equal(2, damage.Count);
        Assert.All(damage, hit =>
        {
            Assert.Same(land, hit.SourceCard);
            Assert.Equal(1, hit.Amount);
        });
    }

    [Fact]
    [ThreeSeatProof("Retreat to Hagra", 1, OpponentWordings.EachOpponent, 2)]
    public async Task TheLandfallModeDrainsBothOpponentsAndGainsOneLifeTotal()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        game.Place(you, "Retreat to Hagra");
        game.Script(you).QueueMode(1);
        await game.EnterAsync(you, "Forest");
        await game.ResolveAsync();

        Assert.Equal(21, you.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol!.LifeTotal);
        Assert.Empty(game.Script(you).TargetRequestsSeen);
    }
}
