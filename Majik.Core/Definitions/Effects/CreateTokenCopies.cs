using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Create tokens with an object's copiable values as the instruction resolves (CR 608.2b, 707.2), with the
    /// instruction's exceptions (CR 707.9). The tokens are created at once (CR 111.1, 614.16).</summary>
    internal sealed record CreateTokenCopies(CopiedObject Of, QuantityDef Count, CopyExceptionsDef? Except = null) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer is var offer && offer != TriggerOffer.None
            ? TriggerOffer.NewToken | offer : TriggerOffer.None;

        internal override BotIntent Intent => BotIntent.Token;

        internal override string? SelfWords => Of.SelfWords;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "create a token copy";

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Count.SourceIn(writer) is { } count
            ? $"new EffectDef.CreateTokenCopies({Of.SourceIn(writer)}, {count}"
                + $"{(Except is null ? "" : $", {Except.SourceIn(writer)}")})"
            : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Of.Resolve(context) is not var (original, referred)) return;
            var count = Count.Evaluate(context);
            if (count > 0)
                await TokenFactory.CreateCopiesAsync(original, context.Controller, context.Resolution, count: count,
                    except: Except?.ToExceptions(), sourceObject: referred).ConfigureAwait(false);
        }
    }
}
