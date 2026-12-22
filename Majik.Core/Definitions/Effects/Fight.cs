using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.14 — the creature in one target slot fights the creature in another. Neither deals damage unless
    /// both are still the targets that were chosen and still creatures (CR 608.2b, 701.14b).</summary>
    public sealed record Fight(int First, int Second) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.Fight({DefinitionLiterals.Number(First)}, {DefinitionLiterals.Number(Second)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            var targets = context.Resolution.ChosenTargets;
            return targets is not null && First < targets.Count && Second < targets.Count
                && targets[First] is [Permanent first] && targets[Second] is [Permanent second]
                    ? Fx.FightTogetherAsync([new(new(first), new(second))], context.Resolution)
                    : ValueTask.CompletedTask;
        }
    }
}
