using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[This] becomes a copy of [an object] until end of turn", with the instruction's exceptions (CR 707.2, 707.9;
    /// layer 1, CR 613.2a; it ends in the cleanup step, CR 514.2). Only copiable values are taken, and nothing enters the
    /// battlefield (CR 707.4). A target that is illegal on resolution is copied by nothing (CR 608.2b), and a source that is
    /// no longer the permanent the ability was activated on stays as it is (CR 400.7).</summary>
    internal sealed record BecomeCopy(CopiedObject Of, string PrintedReference, CopyExceptionsDef? Except = null,
        CopyExceptionWording? Wording = null) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Buff;

        internal override string? SelfWords => PrintedReference;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.BecomeCopy({Of.SourceIn(writer)}, {writer.Self(PrintedReference)}"
            + $"{(Except is null ? "" : $", {Except.SourceIn(writer)}")}"
            + $"{(Wording is null ? "" : $", {(Except is null ? "Wording: " : "")}{Wording.SourceIn(writer)}")})";

        internal override ValueTask Resolve(EffectContext context)
        {
            if (Of.Resolve(context) is var (original, referred))
                CopyUntilEndOfTurn(context, original, referred, Except);
            return ValueTask.CompletedTask;
        }

        /// <summary>The ability's source takes the copiable values of <paramref name="original"/> until end of turn.</summary>
        internal static void CopyUntilEndOfTurn(EffectContext context, Permanent original, ObjectRef? referred,
            CopyExceptionsDef? except)
        {
            var resolution = context.Resolution;
            if (resolution.Source is not Permanent source || !resolution.SourceIsStillThatPermanent(source)
                || ResolvingGame.Effects(resolution, source.ActiveEffects) is not { } effects) return;
            CopyEffects.RegisterCopy(effects, source, original, expiresAtEndOfTurn: true, except: except?.ToExceptions(),
                sourceObject: referred);
        }
    }
}
