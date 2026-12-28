using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever you gain life" (CR 119.9, 603.2c), once for each gain by the player who controls the ability as
    /// the life is gained (CR 109.5, 603.3a). Damage one lifelink source deals at once is one gain, however many objects it
    /// hits, and each of several such sources is its own (CR 702.15e). The firing keeps the amount the replacements left;
    /// a gain of nothing is none (CR 119.9, 614.6). It refers to the source as the object it was: a card that left and
    /// came back is another (CR 400.7).</summary>
    public sealed record LifeGain : TriggerDef
    {
        internal override string Words => "you gain life";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnLifeGainedByPlayer(builtFor);
    }
}
