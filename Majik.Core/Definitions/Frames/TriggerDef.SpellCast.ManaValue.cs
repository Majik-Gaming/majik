using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Rules;
using Majik.Core.Spells;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    public sealed partial record SpellCast
    {
        private readonly ManaValueTest? _manaValue;

        /// <summary>Whether the cast is matched on more than who casts what, which the trigger product reads and plays.</summary>
        internal bool RoutesByProduct =>
            Nth is not null || TargetsAtCast is not AnnouncedTargetTest.None || ManaValue is not null;

        /// <summary>The mana value the spell needs as it is cast, or null for any. Asked once, as the spell becomes cast
        /// (CR 601.2i, 603.2): a number or a counter that changes while the ability waits changes nothing.</summary>
        internal ManaValueTest? ManaValue
        {
            get => _manaValue;
            init
            {
                if (value is not null && (Nth is not null || TargetsAtCast is not AnnouncedTargetTest.None))
                    throw new ArgumentException("A mana value is tested without a cast ordinal or a target test.", nameof(value));
                _manaValue = value;
            }
        }

        /// <summary>CR 202.3: a test of the spell's mana value, with the X announced for it (CR 202.3e) and of the face cast.
        /// What was paid does not matter (CR 118.9c).</summary>
        internal abstract record ManaValueTest
        {
            /// <summary>Whether <paramref name="value"/> passes for the ability on <paramref name="source"/>.</summary>
            internal abstract bool Passes(int value, object source);

            internal bool Matches(ISpell spell, object source) => Passes(SpellManaValue.Of(spell), source);

            /// <summary>"With mana value N or greater".</summary>
            internal sealed record AtLeast(int Value) : ManaValueTest
            {
                internal override bool Passes(int value, object source) => value >= Value;
            }

            /// <summary>"With mana value N or less".</summary>
            internal sealed record AtMost(int Value) : ManaValueTest
            {
                internal override bool Passes(int value, object source) => value <= Value;
            }

            /// <summary>"With mana value equal to the number of [kind] counters on [this permanent]".</summary>
            internal sealed record EqualsCounters(CounterType Counter, string PrintedReference) : ManaValueTest
            {
                internal override bool Passes(int value, object source) =>
                    source is Permanent permanent && value == permanent.Counters.Count(Counter);
            }
        }
    }
}
