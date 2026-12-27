using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InsertedCombatUntapInAGameTests
{
    internal const string WorldAtWar = "World at War";
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType FirstMain = StepStateType.PreCombatMain;
    private const StepStateType Main = StepStateType.PostCombatMain;

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(WorldAtWar, 2)]
    [InlineData(WorldAtWar, 4)]
    public Task TheHandCastAndReboundEachAddASecondAttack(string name, int seats) => PlayWhole(name, seats);

    internal static async Task PlayWhole(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var alice = game.Alice;
        var spell = game.Place(alice, name, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        var script = game.Script(alice);
        script.QueuePriorityAt(FirstMain, _ =>
        {
            game.AddMana(alice, SpellLines.Mana(spell.ManaCost));
            return new PriorityAction.CastSpell(spell, []);
        });
        script.QueueYesNo(true);
        for (var i = 0; i < 4; i++)
            script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        var trace = new List<(StepStateType Step, long? Grant)>();
        var schedule = game.Services.Registries.AdditionalCombats;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.Player != alice) return;
            if (e.StepType is Combat or Main) trace.Add((e.StepType, schedule.ActiveCombatGrantId));
            if (e.StepType == FirstMain && trace.Count > 0)
            {
                Assert.Equal(ZoneType.Graveyard, spell.Zone);
                Assert.Equal(1, schedule.Pending);
            }
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(14, game.Bob.LifeTotal);
        Assert.Equal([(Combat, null), (Main, null), (Combat, 1L), (Main, null)], trace);

        for (var seat = 1; seat < game.Players.Count; seat++)
            await game.RunTurnAsync(game.Players[seat], turn: seat + 2);
        await game.RunTurnAsync(alice, turn: game.Players.Count + 2);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(8, game.Bob.LifeTotal);
        Assert.Equal([(Combat, null), (Main, null), (Combat, 1L), (Main, null),
            (Combat, null), (Main, null), (Combat, 2L), (Main, null)], trace);
    }
}
