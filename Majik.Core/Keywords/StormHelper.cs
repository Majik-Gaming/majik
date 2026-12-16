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
/// Storm (CR 702.40). 702.40a: "When you cast this spell, copy it for each other spell
/// that was cast before it this turn. If the spell has any targets, you may
/// choose new targets for any of the copies."
///
/// <para>The trigger holds nothing of a game. Its firing keeps the spell that was
/// cast, and as it resolves the game it resolves in is asked how many spells were
/// cast before that one, by any player
/// (<see cref="Game.TurnState.SpellsCastBefore"/>). The copies are made by
/// <see cref="SpellCopier"/>: a copy is not cast (CR 707.10), its controller may
/// choose new targets (CR 707.10c), a copy of a permanent spell becomes a token
/// as it resolves (CR 608.3f), and a spell that has left the stack is copied as it
/// last was (CR 608.2h).</para>
/// </summary>
public static class StormHelper
{
    /// <summary>
    /// The storm ability of <paramref name="card"/>. The caller adds it to the
    /// card (<see cref="ICard.AddAbility"/>); the card's zone binds it while the
    /// card is a spell.
    /// </summary>
    internal const string Keyword = "Storm";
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
            // Storm "functions on the stack" (CR 702.40a).
            activeZones: [ZoneType.Stack]) { KeywordName = Keyword, Program = TriggerProgram.OfKeyword(Keyword) };
    }

    private static async ValueTask CopyAsync(ResolutionContext ctx)
    {
        if (ctx.TriggeringCastSpell is not { } spell || ctx.TriggeringObject is not { } named
            || ResolvingGame.TurnState(ctx) is not { } turn || ResolvingGame.Stack(ctx, null) is not { } stack)
            return;

        // CR 608.2h — counted as the ability resolves; only the casts before it (CR 702.40a).
        var count = turn.SpellsCastBefore(named.Object);
        for (var i = 0; i < count; i++)
            await SpellCopier.PushCopyAsync(ctx, stack, spell, ctx.Controller).ConfigureAwait(false);
    }

    // CR 702.40a — "When you cast this spell". A keyword's own condition, with no state:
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
