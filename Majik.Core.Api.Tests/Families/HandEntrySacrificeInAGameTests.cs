using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntrySacrificeInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task SneakAttackHasteSurvivesCleanupWhenSacrificeFails(int seats, bool counter)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        var sneak = game.Place(game.Alice, "Sneak Attack");
        var entrant = (Permanent)game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(entrant);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(sneak.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(entrant.HasEffectiveKeyword("Haste"));

        var stifle = counter ? game.Place(game.Bob, "Stifle", ZoneType.Hand) : null;
        if (stifle is not null)
        {
            game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
            {
                var entry = Assert.Single(game.Services.Stack.TargetableEntries());
                game.AddMana(game.Bob, "U");
                game.Script(game.Bob).QueueTargets([entry]);
                return new PriorityAction.CastSpell(stifle, []);
            });
        }
        else entrant.ChangeController(game.Bob);

        await game.BeginStepAsync(StepStateType.End);
        if (stifle is not null) Assert.Equal(ZoneType.Graveyard, stifle.Zone);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        Assert.True(entrant.IsPresentOnBattlefield);
        await game.RunTurnAsync(game.Bob);
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        Assert.Same(counter ? game.Alice : game.Bob, entrant.Controller);
        Assert.True(entrant.HasEffectiveKeyword("Haste"));
    }
}
