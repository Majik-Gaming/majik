using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever you gain life" (CR 119.9, 603.3a), once for each source that causes a gain.</summary>
    public sealed record LifeGain : TriggerDef
    {
        internal override string Words => "you gain life";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnLifeGainedByPlayer(builtFor);
    }
}
