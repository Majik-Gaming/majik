using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One ability watches its source arrive or leave for any zone (CR 603.6a, 603.6c, 603.10a).</summary>
    public sealed record EntersOrLeavesSelf(string? PrintedReference = null) : TriggerDef
    {
        internal const string Verb = "enters or leaves the battlefield";
        internal override string Words => Verb;
        internal override Referent Referent => Referent.DepartedSource;
        private static readonly EitherSelfEvent Condition = new(SelfEvent.Enters, SelfEvent.Leaves);
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Condition;
    }
}
