using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Keywords;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class GraveyardExileReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheExileCanLoseOneOfFourTargetsAndStillExilesTheRest(int seats)
    {
        foreach (var isActivation in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var selected = Enumerable.Range(0, 4).Select(_ => game.Place(foe, "Hill Giant", ZoneType.Graveyard)).ToArray();
            var another = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            var moves = game.Record<CardMovedEvent>();
            var log = new DecisionLog();
            log.Attach(game.Game);
            game.Script(you).QueueTargets(selected);
            if (isActivation)
            {
                var source = game.Place(you, "Digsite Conservator");
                var exile = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
                DiscoverEffectGame.Stock(game, you, amount: 4);
                game.AddMana(you, "CCCC");
                game.Script(you).QueueYesNo(true);
                Assert.True(await game.ActivateAsync(you, exile));
                Assert.Equal(ZoneType.Graveyard, source.Zone);
                Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                    game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
                Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            }
            else
            {
                var source = game.Place(you, "Shred Memory", ZoneType.Hand);
                game.AddMana(you, "CB");
                Assert.True(await game.CastAsync(you, source));
            }

            // Rules 601.2c and 608.2b: four cards from one graveyard, independently legal on resolution.
            var pick = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseTargets>());
            Assert.Equal((0, 4), (pick.Request.MinTargets, pick.Request.MaxTargets));
            Assert.True(pick.Check(selected).IsLegal);
            Assert.False(pick.Check([selected[0], another]).IsLegal);
            Assert.True(pick.Check([]).IsLegal);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(selected[0], ZoneType.Graveyard, ZoneType.Hand, foe);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Hand, selected[0].Zone);
            Assert.All(selected.Skip(1), card => Assert.Equal(ZoneType.Exile, card.Zone));
            Assert.Equal(ZoneType.Graveyard, another.Zone);
            if (isActivation)
            {
                var discovery = moves.FindIndex(move => move.Card.Name == "Discovery witness" && move.ToZone == ZoneType.Hand);
                var exile = moves.FindIndex(move => selected.Contains(move.Card) && move.ToZone == ZoneType.Exile);
                Assert.True(discovery >= 0 && discovery < exile, "the death trigger resolves before the sacrifice ability");
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShredMemoryTransmutesAtSorceryTimingAndBreakTiesReinforcesAtInstantTiming(int seats)
    {
        using var game = Table.New(Variant.Plain, ["Swamp", "Grizzly Bears", "Hill Giant"], atLeast: seats);
        var you = game.Alice;
        var foe = game.Bob;
        var shred = game.Place(you, "Shred Memory", ZoneType.Hand);
        var ties = game.Place(you, "Break Ties", ZoneType.Hand);
        var creature = (Permanent)game.Place(foe, "Grizzly Bears");
        var transmute = ZoneKeywords.AbilityOf(shred, "Transmute")!;
        var reinforce = Assert.Single(ties.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Label?.StartsWith("Reinforce", StringComparison.Ordinal) == true);
        game.SetTurn(foe, StepStateType.Upkeep);
        game.AddMana(you, "CBBW");
        Assert.False(await game.ActivateAsync(you, transmute));
        Assert.Equal(ZoneType.Hand, shred.Zone);
        Assert.True(await game.ActivateAsync(you, reinforce, creature)); // Rule 702.77a.
        Assert.Equal(ZoneType.Graveyard, ties.Zone);
        Assert.Equal(0, creature.Counters.Count(CounterType.PlusOnePlusOne));
        await game.ResolveAsync();
        Assert.Equal(1, creature.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(you, turn: 2);
        game.AddMana(you, "CBB");
        var revealed = game.Record<CardRevealedEvent>();
        Assert.True(await game.ActivateAsync(you, transmute)); // Rule 702.53a.
        Assert.Equal(ZoneType.Graveyard, shred.Zone);
        await game.ResolveAsync();
        Assert.Equal("Grizzly Bears", Assert.Single(revealed).Card.Name);
        Assert.Equal("Grizzly Bears", Assert.Single(you.Zones.Hand.GetCards()).Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConversionChamberEarnsAndPaysItsChargeCounterAtDifferentTimes(int seats)
    {
        foreach (var targetLeaves in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var chamber = (Permanent)game.Place(you, "Conversion Chamber");
            var abilities = chamber.EffectiveAbilities.OfType<ActivatedAbility>().ToArray();
            Assert.Equal(2, abilities.Length);
            var target = game.Place(game.Players[^1], "Mind Stone", ZoneType.Graveyard);
            game.AddMana(you, "CCCC");
            Assert.False(await game.ActivateAsync(you, abilities[1]));
            Assert.False(chamber.IsTapped);
            Assert.True(await game.ActivateAsync(you, abilities[0], target));
            Assert.True(chamber.IsTapped);
            Assert.Equal(0, chamber.Counters.Count(CounterType.Charge));
            if (targetLeaves)
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Hand, game.Players[^1]);
            await game.ResolveAsync();
            Assert.Equal(targetLeaves ? ZoneType.Hand : ZoneType.Exile, target.Zone);
            Assert.Equal(targetLeaves ? 0 : 1, chamber.Counters.Count(CounterType.Charge)); // Rule 608.2b.
            using (game.Game.EnterScope()) chamber.Untap();
            Assert.Equal(!targetLeaves, await game.ActivateAsync(you, abilities[1]));
            Assert.Equal(0, chamber.Counters.Count(CounterType.Charge));

            await game.ResolveAsync();
            var golems = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
            if (targetLeaves)
                Assert.Empty(golems);
            else
            {
                var golem = Assert.Single(golems);
                Assert.Equal((3, 3), golem.PrintedPowerToughness);
                Assert.True(golem.HasSubtype(CardSubtype.Phyrexian));
                Assert.True(golem.HasSubtype(CardSubtype.Golem));
                Assert.True(golem.HasType(CardType.Artifact));
            }
        }
    }
}
