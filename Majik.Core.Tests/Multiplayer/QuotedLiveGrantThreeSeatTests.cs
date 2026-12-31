using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class QuotedLiveGrantThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Agent of the Iron Throne", 1, OpponentWordings.EachOpponent)]
    public async Task AStolenCommanderMakesBothOfItsControllersOpponentsLoseLife()
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seat, format: GameFormat.Commander);
        var commander = (Permanent)game.Place(game.Alice, Assert.Single(game.CommandersOf(game.Alice)));
        game.Place(game.Alice, "Agent of the Iron Throne");
        commander.ChangeController(game.Bob);
        game.Leave(game.Place(game.Alice, "Darksteel Ingot"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(new[] { 40, 40, 40 }, game.Players.Select(seat => seat.LifeTotal));

        game.Leave(game.Place(game.Bob, "Darksteel Ingot"), ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(new[] { 39, 40, 39 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Relic Vial", 2, OpponentWordings.EachOpponent)]
    public async Task AClericEnablesTheVialToDrainBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Relic Vial");
        game.Place(game.Alice, "Soul Warden");
        var creature = game.Place(game.Alice, "Grizzly Bears");
        var life = game.Players.Select(seat => seat.LifeTotal).ToArray();

        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(new[] { life[0] + 1, life[1] - 1, life[2] - 1 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Hunting Grounds", 1, OpponentWordings.AnOpponent)]
    public async Task ASpellFromEitherOpponentLetsTheEnchantmentControllerPutACreatureIn()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Hunting Grounds");
        for (var i = 0; i < 7; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);

        foreach (var caster in game.Players)
        {
            game.SetTurn(caster);
            var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
            var spell = game.Place(caster, "Ornithopter", ZoneType.Hand);
            if (caster != game.Alice) game.Script(game.Alice).QueueFromHand(creature);
            Assert.True(await game.CastAsync(caster, spell));
            await game.ResolveAsync();
            Assert.Equal(caster == game.Alice ? ZoneType.Hand : ZoneType.Battlefield, creature.Zone);
        }
    }

    [Fact]
    [ThreeSeatProof("Opaline Sliver", 1, OpponentWordings.AnOpponent)]
    public async Task ASliverDrawsWhenEitherOpponentTargetsIt()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), carol: new());
        game.Place(game.Bob, "Opaline Sliver");
        var bearer = game.Place(game.Alice, "Metallic Sliver");
        game.Script(game.Alice).OtherOptionalAnswer = () => true;

        foreach (var caster in game.Players)
        {
            game.SetTurn(caster);
            var spell = game.Place(caster, "Giant Growth", ZoneType.Hand);
            var hand = game.Alice.Zones.Hand.Count;
            game.AddMana(caster, spell.ManaCost);
            Assert.True(await game.CastAsync(caster, spell, bearer));
            await game.ResolveAsync();
            Assert.Equal(hand + (caster == game.Alice ? -1 : 1), game.Alice.Zones.Hand.Count);
        }
    }
}
