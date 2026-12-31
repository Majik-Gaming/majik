using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class GraveyardReturnReleaseRulesTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Flood of Recollection", "UU", "Opt", 2)]
    [InlineData("Flood of Recollection", "UU", "Opt", 4)]
    [InlineData("Treasured Find", "BG", "Forest", 2)]
    [InlineData("Treasured Find", "BG", "Forest", 4)]
    [InlineData("Vivid Revival", "GGGGG", "Dryad Militant", 2)]
    [InlineData("Vivid Revival", "GGGGG", "Dryad Militant", 4)]
    public async Task TheSpellExilesItselfOnlyIfItResolves(string name, string mana, string target, int seats)
    {
        foreach (var outcome in new[] { Resolution.Returned, Resolution.TargetLost, Resolution.Countered })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var returned = game.Place(you, target, ZoneType.Graveyard);
            var spell = game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, mana);
            Assert.True(await game.CastAsync(you, spell, returned));
            Assert.Equal(ZoneType.Stack, spell.Zone);

            if (outcome == Resolution.TargetLost)
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(returned, ZoneType.Graveyard, ZoneType.Exile);
            if (outcome == Resolution.Countered)
                await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);

            // Rules 608.2b, 608.2c and 701.6a: self-exile is an instruction of the resolving spell.
            var moves = game.Record<CardMovedEvent>();
            await game.ResolveAsync();
            var resolved = outcome == Resolution.Returned;
            Assert.Equal(resolved ? ZoneType.Exile : ZoneType.Graveyard, spell.Zone);
            Assert.Equal(resolved ? ZoneType.Hand : outcome == Resolution.TargetLost ? ZoneType.Exile : ZoneType.Graveyard,
                returned.Zone);
            Assert.Equal(spell.Zone, Assert.Single(moves, move => move.Card == spell).ToZone);
            if (resolved)
                Assert.Equal([returned, spell], moves.Where(move => move.Card == returned || move.Card == spell)
                    .Select(move => move.Card));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VividRevivalCanResolveWithoutTargets(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var monocolored = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var hybrid = game.Place(you, "Dryad Militant", ZoneType.Graveyard);
        var spell = game.Place(you, "Vivid Revival", ZoneType.Hand);
        game.AddMana(you, "GGGGG");
        game.Script(you).QueueTargets([]);

        Assert.True(await game.CastAsync(you, spell));
        var offered = Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(hybrid, offered);
        Assert.DoesNotContain(monocolored, offered);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, hybrid.Zone);
        Assert.Equal(ZoneType.Graveyard, monocolored.Zone);
    }

    private enum Resolution { Returned, TargetLost, Countered }
}
