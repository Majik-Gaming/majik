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

    /// <summary>CR 707.10, 107.3a: the fork and the game each exile the X cards of their own Zenith Festival, then the card.</summary>
    [Fact]
    public async Task ZenithFestivalOnTheStack_ExilesTheSameXInTheForkAndInTheGame()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        foreach (var name in (string[])["Forest", "Mountain", "Island", "Swamp"]) game.Place(game.Alice, name, ZoneType.Library);
        var library = game.Alice.Zones.Library.GetCards().OfType<Card>().ToList();
        var card = (Card)game.Place(game.Alice, "Zenith Festival", ZoneType.Graveyard);
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueChoice(options => options);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new HarmonizeAlternativeCost(ManaCost.Parse("{X}{R}{R}")))));

        using (var fork = new GameCopy(game))
        {
            Assert.Equal(3, Assert.IsType<Spell>(fork.Services.Stack.Top).ChosenX);
            await fork.ResolveAsync();
            Assert.Equal(ZoneType.Exile, fork.Of(card).Zone);
            Assert.All(library.Take(3), c => Assert.Equal(ZoneType.Exile, fork.Of(c).Zone));
            Assert.All(library.Take(3), c => Assert.Same(fork.Of(game.Alice),
                fork.Of(c) is Permanent land ? land.RuntimeExileLandPlayAllowedPlayer : fork.Of(c).RuntimeExileCastAllowedCaster));
            Assert.All(library, c => Assert.Equal(ZoneType.Library, c.Zone));
        }

        await game.ResolveAsync();
        Assert.All(library.Take(3), c => Assert.Equal(ZoneType.Exile, c.Zone));
        Assert.Equal(ZoneType.Library, library[3].Zone);
        Assert.Equal(ZoneType.Exile, card.Zone);
    }
}
