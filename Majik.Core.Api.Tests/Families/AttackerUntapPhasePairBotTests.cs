using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Bot policies in a main phase with a combat still ahead (CR 500.8, 505.1a).</summary>
public sealed class AttackerUntapPhasePairBotTests
{
    [Fact]
    public async Task InAMainWithACombatAheadBotsStillPrepareForIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var alice = game.Alice;
        var spell = game.Place(alice, "Relentless Assault", ZoneType.Hand);
        var tokens = game.Place(alice, "Feral Lightning", ZoneType.Hand);
        var copter = (Permanent)game.Place(alice, "Smuggler's Copter");
        game.Place(alice, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(alice, "2RR");
            return new PriorityAction.CastSpell(spell, []);
        });
        var answers = new List<(bool Tokens, bool Crew, bool BlockerIsSpare)>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType != StepStateType.PostCombatMain) return;
            game.Script(alice).QueuePriorityAt(e.StepType, context =>
            {
                answers.Add((
                    !TurnChangePolicy.HoldsSpell(context.SpellDefinitions!(tokens, alice), tokens, alice, context),
                    copter.Abilities.OfType<ActivatedAbility>().Single().WouldChangeAnythingNow(context),
                    TapCostPolicy.SpareForResolution(game.Bob, [blocker]).Contains(blocker)));
                return PriorityAction.Pass;
            });
        });

        await game.RunTurnAsync(alice);

        // The first main follows the added combat and has the ordinary one ahead. The second is the turn's last.
        Assert.Equal([(true, true, false), (false, false, true)], answers);
    }
}
