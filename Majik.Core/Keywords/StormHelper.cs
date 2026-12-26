using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.40. Read the cast's ordinal in the turn ledger once per firing. The shared
/// copier retains the cast's choices and last known values (CR 608.2h, 707.10).
/// </summary>
public static class StormHelper
{
    internal const string Keyword = "Storm";

    /// <summary>
    /// The storm ability of <paramref name="card"/>. The caller adds it to the
    /// card (<see cref="ICard.AddAbility"/>); the card's zone binds it while the
    /// card is a spell.
    /// </summary>
    public static TriggeredAbility Build(ICard card, Player controller) => Build(card, controller, restored: null);

    internal static TriggeredAbility Build(ICard card, Player controller, TriggerIdentity? restored)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(controller);

        return new TriggeredAbility(
            restored, source: card,
            controller: controller,
            condition: new ThisSpellCast(),
            effects: [new Effect("Storm — copy this spell for each spell cast before it this turn (CR 702.40a)", CopyAsync)],
            activeZones: [ZoneType.Stack]) { KeywordName = Keyword, Program = TriggerProgram.OfKeyword(Keyword) };
    }

    private static async ValueTask CopyAsync(ResolutionContext ctx)
    {
        if (ctx.TriggeringCastSpell is not { } spell || ctx.TriggeringObject is not { } named
            || ResolvingGame.TurnState(ctx) is not { } turn || ResolvingGame.Stack(ctx, null) is not { } stack)
            return;

        // CR 608.2h — counted as the ability resolves; only the casts before it (CR 702.40a).
        var count = turn.SpellsCastBefore(named.Object);
        for (var i = 0; i < count && ctx.Controller.IsInGame; i++)
            await SpellCopier.PushCopyAsync(ctx, stack, spell, ctx.Controller).ConfigureAwait(false);
    }

    // CR 702.40a. The trigger condition has no state of its own:
    // a copy of the game carries the trigger, waiting or on the stack.
    private sealed class ThisSpellCast : ITriggerCondition
    {
        public Type EventType => typeof(SpellCastEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability)
        {
            if (e is not SpellCastEvent cast || !ReferenceEquals(cast.Spell.Card, ability.Source)
                || ability is not TriggeredAbility trigger || cast.Spell.Card is not Card card)
                return false;
            trigger.SetTriggeringObject(card);
            trigger.SetTriggeringCastSpell(cast.Spell);
            return true;
        }
    }
}
