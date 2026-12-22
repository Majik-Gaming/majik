using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Create a token with the target's copiable values as the instruction resolves (CR 608.2b, 707.2), with the
    /// instruction's exceptions (CR 707.9).</summary>
    internal sealed record CreateTokenCopy(Affected.Target Of, CopyExceptionsDef? Except = null) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) => Of.SourceIn(writer) is { } target
            ? $"new EffectDef.CreateTokenCopy({target}{(Except is null ? "" : $", {Except.SourceIn(writer)}")})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Of.Resolve(context) is [Permanent target])
                await TokenFactory.CreateCopiesAsync(target, context.Controller, context.Resolution,
                    except: Except?.ToExceptions()).ConfigureAwait(false);
        }
    }
}
