using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>The spell's own committed cast (CR 113.6k, 601.2i, 603.2).</summary>
    public sealed record SelfCast : TriggerDef
    {
        internal override string Words => "you cast this spell";
        internal override bool NamesExactCast => true;
        internal override Referent Referent => Referent.Source;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new ThisSpellCast();
    }
    /// <summary>One ability for the spell's cast and the permanent's declared attack (CR 113.6k, 508.3a, 603.2).</summary>
    public sealed record CastOrAttacksSelf : TriggerDef
    {
        private static readonly EitherSelfEvent Condition = new(SelfEvent.Cast, SelfEvent.Attacks);

        internal override string Words => "you cast this spell and whenever this creature attacks";
        internal override Referent Referent => Referent.None;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Condition;
    }
}
