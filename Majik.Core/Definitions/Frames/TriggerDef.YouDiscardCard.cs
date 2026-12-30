using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing for each card the controller discards (CR 603.2c, 701.9a).</summary>
    public sealed record YouDiscardCard : TriggerDef
    {
        internal override string Words => "you discard a card";
        internal override Referent Referent => Referent.DiscardedCard;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.YouDiscard();
    }
}
