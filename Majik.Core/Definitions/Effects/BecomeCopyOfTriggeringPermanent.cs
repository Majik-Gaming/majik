using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[This] becomes a copy of it until end of turn", "it" being the permanent the trigger event named, with the
    /// instruction's exceptions (CR 707.2, 707.9; layer 1, CR 613.2a; CR 514.2). A permanent that has left is copied from its
    /// last known copiable values (CR 608.2h). A source that is no longer the permanent that triggered stays as it is
    /// (CR 400.7).</summary>
    internal sealed record BecomeCopyOfTriggeringPermanent(string PrintedReference, CopyExceptionsDef? Except = null) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Buff;

        internal override string? SelfWords => PrintedReference;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.BecomeCopyOfTriggeringPermanent({writer.Self(PrintedReference)}"
            + $"{(Except is null ? "" : $", {Except.SourceIn(writer)}")})";

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (resolution.TriggeringObject is not { Card: Permanent entered } named
                || resolution.Source is not Permanent source || !resolution.SourceIsStillThatPermanent(source)
                || ResolvingGame.Effects(resolution, source.ActiveEffects) is not { } effects) return ValueTask.CompletedTask;
            CopyEffects.RegisterCopy(effects, source, entered, expiresAtEndOfTurn: true, except: Except?.ToExceptions(),
                sourceObject: named.Object);
            return ValueTask.CompletedTask;
        }
    }
}
