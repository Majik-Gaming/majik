using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Abilities;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.7, 608.2b, 701.3. Move this attachment to the chosen target or the exact entrant.</summary>
    internal sealed record AttachSource(string PrintedSource, Affected Bearer) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Buff;
        internal override string SelfWords => PrintedSource;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Bearer.SourceIn(writer) is { } bearer ? $"new EffectDef.AttachSource({writer.Self(PrintedSource)}, {bearer})" : null;

        internal override string OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "Attach to the entering creature";

        internal (Permanent Source, Permanent Bearer)? Move(EffectContext context) =>
            context.Source is { } source && context.Resolution.SourceIsStillThatPermanent(source)
            && Bearer.Resolve(context) is [Permanent bearer] && AttachmentMove.CanAttach(source, bearer)
                ? (source, bearer) : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Source is { } source && Bearer.Resolve(context) is [Permanent bearer])
                AttachmentMove.Try(context.Resolution, source, bearer);
            return ValueTask.CompletedTask;
        }
    }
}
