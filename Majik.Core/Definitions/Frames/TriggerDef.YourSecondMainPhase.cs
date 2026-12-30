using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 505.1a–b, 603.2. A turn's second main phase, including one from an inserted phase.</summary>
    public sealed record YourSecondMainPhase : TriggerDef
    {
        internal override string Words => "beginning of your second main phase";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnSecondMainBegin(builtFor);
    }
}
