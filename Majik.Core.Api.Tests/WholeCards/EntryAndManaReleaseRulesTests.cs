using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class EntryAndManaReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FarsightAdeptDrawsInTurnOrderUnlessItsTargetLeaves(int seats)
    {
        foreach (var (opponentsTurn, targetLeaves) in new[] { (false, false), (true, false), (false, true) })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var target = game.Players[^1];
            var active = opponentsTurn ? target : you;
            game.SetTurn(active);
            game.Script(you).QueueTargets([target]);
            var drawn = game.Record<CardDrawnEvent>();
            await game.EnterAsync(you, "Farsight Adept");
            Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
            Assert.Empty(drawn);
            Assert.DoesNotContain(you, Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates);

            if (targetLeaves)
                using (game.Game.EnterScope()) game.Game.Leave(target, LeaveReason.Conceded);
            await game.ResolveAsync();

            // Rules 101.4, 121.2c and 608.2b.
            var expected = targetLeaves ? [] : opponentsTurn ? new[] { target, you } : new[] { you, target };
            Assert.Equal(expected, drawn.Select(draw => draw.Player));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ImplementsOfSacrificePaysItsCostAndProducesOneColorWithoutUsingTheStack(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Implements of Sacrifice");
        var options = source.EffectiveAbilities.OfType<ManaAbility>().ToArray();
        Assert.Equal(new[] { "WW", "UU", "BB", "RR", "GG" }.Select(ManaCost.Parse),
            options.Select(ability => ability.ManaGenerated));
        var action = new PriorityAction.ActivateManaAbility(source, options[3]);
        Assert.False(await game.ActAsync(you, action));
        Assert.True(source.IsPresentOnBattlefield);
        Assert.False(source.IsTapped);

        // Rules 605.1a and 605.3b: no target, no priority round and no split-color output.
        game.AddMana(you, "C");
        Assert.True(await game.ActAsync(you, action));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("RR")), you.ManaPool.Counts);
        Assert.Empty(game.Services.Stack.GetAll());
    }
}
