using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Game;

// CR 725.2 — the initiative's inherent abilities: no source, controlled by the
// player who had the initiative when they triggered.
internal static class InitiativeTriggers
{
    internal const string TakeoverKind = "InitiativeTakeover";

    internal static string? KindOf(ITriggeredAbility ability) =>
        ability.Condition is CreaturesHitHolder ? TakeoverKind : null;

    internal static TriggeredAbility Takeover(Player holder) => new(
        source: "The initiative",
        controller: holder,
        condition: new CreaturesHitHolder(),
        effects: [new TakeAsThatPlayer()]);

    // CR 510.2, 603.2c. One event per controller and damaged player for a
    // damage step, after redirection and prevention. "That player" is the one
    // who controlled the creatures then: the event names a player, so a later
    // control change does not alter it.
    private sealed class CreaturesHitHolder : ICopiableRulesTrigger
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
