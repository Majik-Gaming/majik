using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatKickedEntryTests
{
    [Fact]
    [ThreeSeatProof("Ghitu Amplifier", 2, OpponentWordings.AnOpponent)]
    public async Task TheKickedTriggerCanReturnTheThirdSeatsCreature()
    {
        using var game = new TestGame(carol: new());
        var home = game.Place(game.Alice, "Grizzly Bears");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Grizzly Bears");
        var source = game.Place(game.Alice, "Ghitu Amplifier", ZoneType.Hand);
        var cost = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(source));
        game.AddMana(game.Alice, "{R}{U}{U}{U}{U}");
        game.Script(game.Alice).QueueTargets([second]);

        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(source, [], AdditionalCosts: [cost])));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, home.Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
        var asked = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(first, asked.LegalCandidates);
        Assert.Contains(second, asked.LegalCandidates);
        Assert.DoesNotContain(home, asked.LegalCandidates);
    }

    [Fact]
    [ThreeSeatProof("Hallar, the Firefletcher", 2, OpponentWordings.EachOpponent)]
    public async Task HallarAddsTheCounterBeforeDamagingBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var hallar = (Permanent)game.Place(game.Alice, "Hallar, the Firefletcher");
        using (game.Game.EnterScope()) hallar.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var spell = game.Place(game.Alice, "Skyclave Relic", ZoneType.Hand);
        game.AddMana(game.Alice, "6");

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(spell)!])));
        await game.ResolveAsync();

        Assert.Equal(3, hallar.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(new[] { 20, 17, 17 }, game.Players.Select(player => player.LifeTotal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ThreeSeatProof("Maddening Cacophony", 2, OpponentWordings.EachOpponent)]
    public async Task MaddeningCacophonyUsesEachOpponentsOwnLibrary(bool kicked)
    {
        using var game = new TestGame(carol: new());
        for (var i = 0; i < 11; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        for (var i = 0; i < 9; i++) game.Place(game.Carol, "Island", ZoneType.Library);
        var libraries = game.Players.Select(player => player.Zones.Library.CardsView.ToArray()).ToArray();
        var spell = game.Place(game.Alice, "Maddening Cacophony", ZoneType.Hand);
        game.AddMana(game.Alice, kicked ? "4UU" : "1U");

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(spell)!] : [])));
        await game.ResolveAsync();

        Assert.Equal(libraries[0], game.Alice.Zones.Library.CardsView);
        Assert.Equal(libraries[1].Skip(kicked ? (libraries[1].Length + 1) / 2 : 8), game.Bob.Zones.Library.CardsView);
        Assert.Equal(libraries[2].Skip(kicked ? (libraries[2].Length + 1) / 2 : 8), game.Carol.Zones.Library.CardsView);
    }
}
