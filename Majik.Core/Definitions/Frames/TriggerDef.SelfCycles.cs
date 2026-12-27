using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>When this card is discarded to pay its own cycling or typecycling cost (CR 702.29c, 702.29e).</summary>
    public sealed record SelfCycles : TriggerDef
    {
        internal override string Words => "you cycle this card";
        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new CycleWatch(source);

        /// <summary>What must happen when <paramref name="activation"/>, a cycling ability of a card in a hand, is paid
        /// for (CR 702.29c). Null when nothing does, or when the player may decline it.</summary>
        internal static TriggeredAbilityDef? RequiredBy(IActivatedAbility activation)
        {
            if (activation is not ActivatedAbility
                { Definition: CyclingDef, Source: ICard { Zone: Zones.ZoneType.Hand } card }) return null;
            foreach (var ability in card.Abilities)
                if (ability is TriggeredAbility { Definition: { When: SelfCycles, Optional: false, If: null } frame })
                    return frame;
            return null;
        }
    }

    private sealed class CycleWatch(ICard source) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(CardCycledEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
            occurrence is CardCycledEvent cycled && ReferenceEquals(cycled.Card, source)
                && ReferenceEquals(cycled.Player, ability.Controller);
    }
}
