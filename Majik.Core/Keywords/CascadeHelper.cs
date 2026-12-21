using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// One instance of cascade (CR 702.85a) that a spell has because an effect gave it, as opposed to one the card
/// prints (a printed cascade is the card's own trigger, for example <c>BloodbraidElfFactory</c>). "When you cast this
/// spell, exile cards from the top of your library until you exile a nonland card whose mana value is less than this
/// spell's mana value. You may cast that card without paying its mana cost if the resulting spell's mana value is less
/// than this spell's mana value. Then put all cards exiled this way that weren't cast on the bottom of your library in
/// a random order." The work is <see cref="CascadeAction.CascadeAsync"/>.
///
/// <para>Each instance is a triggered ability of its own (CR 702.85b), made for one cast: a spell with two grants
/// and a printed cascade has three, each with its own firing. The trigger holds the spell's mana value as it was cast
/// (CR 202.3e: the value chosen for X is part of it, CR 601.2i), so it resolves with the same value after the spell has
/// been countered or has otherwise left the stack (CR 608.2h). Like <see cref="StormHelper"/> it holds nothing of a
/// game and is a <see cref="TriggerProgram.KeywordProgram"/>, so a copy of the game carries a firing waiting or on the
/// stack by building it again for the copy's own spell and seat.</para>
/// </summary>
public static class CascadeHelper
{
    internal const string Keyword = "Cascade";

    /// <summary>The cascade trigger of <paramref name="spell"/>, cast by <paramref name="caster"/>, whose mana value
    /// as cast is <paramref name="manaValue"/>.</summary>
    internal static TriggeredAbility Build(ICard spell, Player caster, int manaValue, TriggerIdentity? restored = null)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentOutOfRangeException.ThrowIfNegative(manaValue);

        return new TriggeredAbility(
            restored, source: spell,
            controller: caster,
            condition: new ThisSpellCast(),
            effects: [new Effect($"{spell.Name} — Cascade (CR 702.85a)",
                async ctx => await CascadeAction.CascadeAsync(ctx, ctx.Controller, manaValue).ConfigureAwait(false))],
            // Cascade functions only while the spell is on the stack (CR 702.85a).
            activeZones: [ZoneType.Stack])
        {
            KeywordName = Keyword,
            KeywordValue = manaValue,
            Program = TriggerProgram.OfKeyword(Keyword, manaValue),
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
