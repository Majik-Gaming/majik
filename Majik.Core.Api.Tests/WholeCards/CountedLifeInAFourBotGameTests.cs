using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CountedLifeInAFourBotGameTests
{
    [Theory]
    [InlineData("Divine Offering", true, 47)]
    [InlineData("Divine Offering", false, 53)]
    [InlineData("Sever Soul", true, 47)]
    [InlineData("Sever Soul", false, 53)]
    public async Task TheBotCastsTheRemovalAtAnOpponentsPermanentAndGainsLife(string name, bool client, int seed)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 10).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == client
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var creatureSpell = name == "Sever Soul";
        for (var i = 0; i < (creatureSpell ? 5 : 2); i++)
            game.Place(game.Alice, creatureSpell ? "Swamp" : "Plains");
        var own = game.Place(game.Alice, creatureSpell ? "Grizzly Bears" : "Ornithopter");
        var opposing = game.Place(game.Bob, creatureSpell ? "Colossal Dreadmaw" : "Juggernaut");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var life = game.Record<LifeChangedEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5).WaitAsync(HangGuard.Bound);

        var cast = Assert.Single(casts, entry => entry.Spell.Card == spell);
        Assert.Same(opposing, Assert.Single(Assert.IsType<Spell>(cast.Spell).ChosenTargets));
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);
        Assert.Contains(life, change => change.Player == game.Alice
            && change.NewLife - change.PreviousLife == (creatureSpell ? 6 : 4));
        Assert.Empty(faults.Faults);
    }
}
