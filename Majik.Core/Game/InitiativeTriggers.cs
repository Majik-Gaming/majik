using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Simulation;

namespace Majik.Core.Game;

// CR 727.2 — the initiative's inherent abilities: no source, controlled by the
// player who had the initiative when they triggered.
internal static class InitiativeTriggers
{
    internal const string TakeoverKind = "InitiativeTakeover";
    internal const string UpkeepKind = "InitiativeUpkeepVenture";
    internal const string TakenKind = "InitiativeTakenVenture";

    internal static string? KindOf(ITriggeredAbility ability) => ability.Condition switch
    {
        CreaturesHitHolder => TakeoverKind,
        HolderUpkeep => UpkeepKind,
        HolderTookIt => TakenKind,
        _ => null,
    };

    internal static TriggeredAbility Upkeep(Player holder, TriggerIdentity? restored = null) => new(
        restored,
        source: "The initiative",
        controller: holder,
        condition: new HolderUpkeep(),
        effects: [VentureEffect.ForEventPlayer(VentureQuality.Undercity)]) { Program = TriggerProgram.OfRule(RuleTrigger.InitiativeUpkeep) };

    internal static TriggeredAbility Taken(Player holder, TriggerIdentity? restored = null) => new(
        restored,
        source: "The initiative",
        controller: holder,
        condition: new HolderTookIt(),
        effects: [VentureEffect.ForEventPlayer(VentureQuality.Undercity)]) { Program = TriggerProgram.OfRule(RuleTrigger.InitiativeTaken) };

    internal static TriggeredAbility Takeover(Player holder, TriggerIdentity? restored = null) => new(
        restored,
        source: "The initiative",
        controller: holder,
        condition: new CreaturesHitHolder(),
        effects: [new TakeAsThatPlayer()]) { Program = TriggerProgram.OfRule(RuleTrigger.InitiativeTakeover) };

    // CR 510.2, 603.2c. One event per controller and damaged player for a
    // damage step, after redirection and prevention. "That player" is the one
    // who controlled the creatures then: the event names a player, so a later
    // control change does not alter it.
    private sealed class CreaturesHitHolder : ITriggerCondition
    {
        public Type EventType => typeof(CreaturesHitPlayer);

        public bool Matches(GameEvent e, ITriggeredAbility ability)
        {
            if (e is not CreaturesHitPlayer { Damaged: { HasLost: false } damaged } hit
                || !ReferenceEquals(damaged, ability.Controller)
                || ability is not TriggeredAbility trigger)
                return false;

            trigger.SetTriggeringPlayer(hit.Controller);
            return true;
        }
    }

    // CR 727.2 — "at the beginning of the upkeep of the player who has the
    // initiative, that player ventures into Undercity".
    private sealed class HolderUpkeep : ITriggerCondition
    {
        public Type EventType => typeof(StepStartedEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability)
        {
            if (e is not StepStartedEvent { StepType: StepStateType.Upkeep, Player: { HasLost: false } player }
                || !ReferenceEquals(player, ability.Controller)
                || ability is not TriggeredAbility trigger)
                return false;

            trigger.SetTriggeringPlayer(player);
            return true;
        }
    }

    // CR 727.2, 727.4-5 — "whenever a player takes the initiative, that player
    // ventures into Undercity": a change, a retake and a succession alike. The
    // taker holds it, and its listeners are installed, when the event is raised.
    private sealed class HolderTookIt : ITriggerCondition
    {
        public Type EventType => typeof(InitiativeTakenEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability)
        {
            if (e is not InitiativeTakenEvent { Taker: { HasLost: false } taker }
                || !ReferenceEquals(taker, ability.Controller)
                || ability is not TriggeredAbility trigger)
                return false;

            trigger.SetTriggeringPlayer(taker);
            return true;
        }
    }

    private sealed class TakeAsThatPlayer : IEffect
    {
        public string Description => "The attacking player takes the initiative";

        public ValueTask ExecuteAsync(ResolutionContext resolution)
        {
            // CR 800.4a — a player who has left takes nothing.
            if (resolution is { Controller.Game: { } game, TriggeringPlayer: { } player })
                game.TakeInitiative(player);
            return ValueTask.CompletedTask;
        }
    }
}
