using Majik.Core.CardText;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 106.3–4. Add a fixed mana payload with the resolving ability's source.</summary>
    internal sealed record AddFixedMana(string Mana) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.AddFixedMana({DefinitionLiterals.Literal(Mana)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            Fx.AddMana(context.Controller, Mana, context.Resolution.ManaSource(context.SourceCard));
            return ValueTask.CompletedTask;
        }
    }
}
