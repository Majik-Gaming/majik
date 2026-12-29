using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// One instance of printed or granted cascade (CR 702.85a). <see cref="CascadeAction.CascadeAsync"/>
/// exiles to an eligible nonland hit, offers the free cast, and returns the remaining cards to the library.
///
/// <para>Each instance is a triggered ability of its own (CR 702.85c): a spell with two grants
/// and a printed cascade has three, each with its own firing. Each firing holds the spell's mana value as it was cast
/// (CR 202.3e: the value chosen for X is part of it, CR 601.2i), so it resolves with the same value after the spell has
/// been countered or has otherwise left the stack (CR 608.2h). Like <see cref="StormHelper"/> it holds nothing of a
/// game and is a <see cref="TriggerProgram.KeywordProgram"/>, so a copy of the game carries a firing waiting or on the
/// stack by building it again for the copy's own spell and seat.</para>
/// </summary>
public static class CascadeHelper
{
    internal const string Keyword = "Cascade";

    /// <summary>One instance on <paramref name="spell"/>, printed or given as <paramref name="caster"/> casts it.</summary>
    internal static TriggeredAbility Build(ICard spell, Player caster, TriggerIdentity? restored = null)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(caster);

        return new TriggeredAbility(
            restored, source: spell,
            controller: caster,
            condition: new ThisSpellCast(),
            effects: [new Effect($"{spell.Name} — Cascade (CR 702.85a)",
                // CR 202.3e, 608.2h. The firing holds the value announced on the cast. Every firing matched a cast, so one
                // without it is a fault of the engine and never a cascade that finds nothing.
                async ctx => await CascadeAction.CascadeAsync(ctx, ctx.Controller, ctx.TriggeringAmount
                    ?? throw new InvalidOperationException("Cascade needs the spell's mana value as cast.")).ConfigureAwait(false))],
            // Cascade functions only while the spell is on the stack (CR 702.85a).
            activeZones: [ZoneType.Stack])
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };
    }

    // CR 702.85a — "When you cast this spell". A keyword's own condition, with no state: a copy of the game carries
    // the trigger, waiting or on the stack.
    private sealed class ThisSpellCast : ITriggerCondition
    {
        public Type EventType => typeof(SpellCastEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            e is SpellCastEvent cast && ReferenceEquals(cast.Spell.Card, ability.Source)
            && ReferenceEquals(cast.Spell.Controller, ability.Controller);
    }
}
