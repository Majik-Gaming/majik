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
    }

    private sealed class CycleWatch(ICard source) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(CardCycledEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
            occurrence is CardCycledEvent cycled && ReferenceEquals(cycled.Card, source)
                && ReferenceEquals(cycled.Player, ability.Controller);
    }
}
