using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>A death or a departure of this turn (CR 700.4, 603.10a), which combat can still bring.</summary>
    internal static bool AsksADeath(ConditionDef condition) => condition is CountAtLeast
    {
        Negated: false,
        Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.CreatureDeaths or QuantityDef.TurnFact.Departures },
    };

    /// <summary>The one of the two that asks for a permanent of your own (CR 603.10a).</summary>
    internal static bool AsksADeparture(ConditionDef condition) => condition is CountAtLeast
    {
        Negated: false,
        Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.Departures },
    };

    /// <summary>A threshold on a turn or cast record, read when the frame asks for it (CR 608.2c, 614.12).</summary>
    public sealed record CountAtLeast(QuantityDef Count, int Minimum) : ConditionDef
    {
        public bool Negated { get; init; }

        /// <summary>The printed words are the other ones of the same condition: "a permanent you controlled left the
        /// battlefield this turn" for "… under your control …", "you gained N or more life" for "you've gained …".</summary>
        public bool OtherWording { get; init; }

        internal override bool AsksTheSource => Count.NeedsCastValues;
        internal override bool AsksOnlyPlayers => Count.CanReadForPlayer;
        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null) =>
            Meets(Count.ForCast(you, spell));

        internal Payments.PaymentPreference? PaymentWish(bool unless = false) =>
            Count.PaymentWish is { } wish ? unless != Negated ? wish with { AtMost = Minimum - 1 } : wish with { AtLeast = Minimum } : null;

        internal override bool Holds(EffectContext context) => Meets(Count.Evaluate(context));

        internal override bool Holds(Permanent source, Player you) => Meets(Count.OnSource(source, you));

        internal override bool HoldsOnEntry(ZoneMoveIntent entry, Permanent source, Player you) =>
            Meets(Count.OnEntry(entry, source, you));

        internal override Func<Abilities.TriggeredAbility, bool> BindTriggerCheck() =>
            firing => firing.Source is Permanent source && Holds(source, firing.Controller);

        internal override ObjectFilter AsFilter() => Negated ? !Count.AtLeastForPlayer(Minimum) : Count.AtLeastForPlayer(Minimum);

        internal bool Meets(int current) => (current >= Minimum) != Negated;
    }
}
