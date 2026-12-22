using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>CR 702.180a. A harmonize spell on the stack keeps its exile in a copy of the game.</summary>
public sealed class HarmonizeForkTests
{
    [Fact]
    public async Task AHarmonizedSpellOnTheStack_IsExiledInTheForkAndInTheGame()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = (Card)game.Place(game.Alice, "Unending Whisper", ZoneType.Graveyard);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new HarmonizeAlternativeCost(ManaCost.Parse("{5}{U}")))));

        using (var fork = new GameCopy(game))
        {
            var spell = Assert.IsType<Spell>(fork.Services.Stack.Top);
            Assert.True(spell.ExileWhenLeavesStack);
            await fork.ResolveAsync();
            Assert.Equal(ZoneType.Exile, fork.Of(card).Zone);
            Assert.Equal(ZoneType.Stack, card.Zone);
        }

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
    }
}
