using Majik.Bot.Combat;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class StaticCombatForecastTests
{
    [Fact]
    public void ASourceKilledByFirstStrikeStopsReducingRegularDamage()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, new Creature("First Striker", "", 5, 2));
        first.AddAbility(new KeywordAbility("First strike"));
        var corsair = (Permanent)game.Place(game.Alice, "Kitesail Corsair");
        var haunter = (Permanent)game.Place(game.Bob, "Haunter of Nightveil");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();

        Permanent[] attackers = [first, corsair];
        var pump = AttackerPumpForecast.For(game.Alice)!;
        var sizes = pump.Project(attackers, out var combat);
        Assert.Equal(1, sizes[corsair].Damage);
        var blockers = new BlockPlan([new(haunter, first)]);
        var forecast = BlockCombatEval.ProjectDamage(blockers, attackers, boosted: sizes, combat: combat!.WithBlocks(blockers));

        Assert.Equal(2, forecast.Through);
        Assert.True(haunter.IsPresentOnBattlefield);
        Assert.Equal(1, corsair.GetEffectivePower());
    }
}
