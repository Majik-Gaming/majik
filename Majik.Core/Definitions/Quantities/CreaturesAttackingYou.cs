using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The current creatures attacking the resolving controller directly (CR 109.5, 508.1b, 508.4, 608.2h).</summary>
    public sealed record CreaturesAttackingYou : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Player you) => CombatStatus.Of(you)?.CountCreaturesAttackingPlayer(you) ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CreaturesAttackingYou()";
    }
}
