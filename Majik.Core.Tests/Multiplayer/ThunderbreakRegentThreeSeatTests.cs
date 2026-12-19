using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThunderbreakRegentThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Thunderbreak Regent", 2, OpponentWordings.AnOpponent)]
    public async Task CarolsSpellDealsHerSeparateHitsForTheTwoDragons()
    {
        using var game = new TestGame(carol: new());
        var regent = game.Place(game.Alice, "Thunderbreak Regent");
        var changeling = game.Place(game.Alice, "Universal Automaton");
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Carol, "Panic Attack", ZoneType.Hand);
        var damage = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Carol);
        game.AddMana(game.Carol, "2R");

        game.Script(game.Carol).QueueTargets([regent, changeling, bear]);
        Assert.True(await game.ActAsync(game.Carol, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        Assert.Equal(2, damage.Count);
        Assert.All(damage, hit =>
        {
            Assert.Same(regent, hit.SourceCard);
            Assert.Same(game.Carol, hit.TargetPlayer);
            Assert.Equal(3, hit.Amount);
        });
        Assert.Equal(new[] { 20, 20, 14 }, game.Players.Select(p => p.LifeTotal));
    }
}
