using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing for each gain by the controller or an opponent (CR 109.5, 119.9, 603.2c, 603.3a).
    /// Damage one lifelink source deals at once is one gain, however many objects it
    /// hits, and each of several such sources is its own (CR 702.15e). The firing keeps the amount the replacements left;
    /// a gain of nothing is none (CR 119.9, 614.6). It refers to the source as the object it was: a card that left and
    /// came back is another (CR 400.7).</summary>
    public sealed record LifeGain(TriggerPlayer Who = TriggerPlayer.You) : TriggerDef
    {
        public TriggerPlayer Who { get; } = Who is TriggerPlayer.You or TriggerPlayer.AnOpponent
            ? Who : throw new ArgumentOutOfRangeException(nameof(Who));

        internal override Referent Referent => Who == TriggerPlayer.You ? Referent.None : Referent.TriggeringPlayer;

        internal override string Words => Who == TriggerPlayer.You ? "you gain life" : "an opponent gains life";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Who == TriggerPlayer.You
            ? Triggers.OnLifeGainedByPlayer(builtFor)
            : Triggers.OnLifeGainedByOpponent(builtFor);
    }
}
