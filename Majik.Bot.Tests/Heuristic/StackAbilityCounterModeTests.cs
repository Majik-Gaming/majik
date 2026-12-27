using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Bot.Tests.Heuristic;

public sealed class StackAbilityCounterModeTests
{
    [Theory]
    [InlineData(3, true, true)]
    [InlineData(4, true, false)]
    [InlineData(3, false, false)]
    [InlineData(4, false, true)]
    public async Task EpiphanyCountersAnOpposingAbilityButKeepsItsOwn(int seats, bool opposing, bool client)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, deck, dave: seats == 4 ? deck : null);
        var foe = game.Players[^1];
        var own = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var rival = (Permanent)game.Place(foe, "Shivan Dragon");
        var ownTarget = await Activate(game.Alice, own);
        var enemyTarget = opposing ? await Activate(foe, rival) : null;
        var spell = game.Place(game.Alice, "Sublime Epiphany", ZoneType.Hand);
        game.AddMana(game.Alice, "4UU");
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());

        Assert.False(EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false));
        Assert.True(await game.CastAsync(game.Alice, spell));
        var targets = Assert.IsType<Spell>(game.Services.Stack.Top).ChosenTargets;
        Assert.DoesNotContain(ownTarget, targets);
        Assert.Contains(game.Alice, targets);
        if (enemyTarget is not null) Assert.Contains(enemyTarget, targets);
        await game.ResolveAsync();

        Assert.Equal(6, own.GetEffectivePower());
        Assert.Equal(5, rival.GetEffectivePower());

        async Task<StackEntry> Activate(Player player, Permanent dragon)
        {
            game.AddMana(player, "R");
            Assert.True(await game.ActivateAsync(player, Assert.Single(dragon.Abilities.OfType<IActivatedAbility>())));
            return Assert.IsType<StackEntry>(game.Services.Stack.TargetableOnStack()[^1]);
        }
    }
}
