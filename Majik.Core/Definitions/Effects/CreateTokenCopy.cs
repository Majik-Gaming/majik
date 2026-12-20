using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Create a token with the target's copiable values as the instruction resolves (CR 608.2b, 707.2).</summary>
    internal sealed record CreateTokenCopy(Affected.Target Of) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) => Of.SourceIn(writer) is { } target
            ? $"new EffectDef.CreateTokenCopy({target})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Of.Resolve(context) is [Permanent target])
                await TokenFactory.CreateCopiesAsync(target, context.Controller, context.Resolution).ConfigureAwait(false);
        }
    }
}
