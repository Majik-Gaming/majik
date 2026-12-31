using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Tokens;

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

        internal override string OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "attach to the entering creature";

        /// <summary>The move as its question names it. A face-down creature has no name (CR 708.2a).</summary>
        internal static string Words((Permanent Source, Permanent Bearer) move)
        {
            var source = CardNames.Current(move.Source).Display;
            var bearer = CardNames.Current(move.Bearer).Display;
            return $"attach {(source.Length == 0 ? "this permanent" : source)} to {(bearer.Length == 0 ? "the face-down creature" : bearer)}";
        }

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

        internal ValueTask AttachToCreatedToken(EffectContext context, IReadOnlyList<TokenFactory.TokenEntrant> entrants) =>
            Bearer is Affected.CreatedToken created && context.SourceCard is Permanent equipment
                ? EquipmentEntry.AttachToOneOfAsync(context.Resolution, equipment, entrants, context.Controller,
                    optional: created.Wording == Affected.TokenAttachWording.Optional)
                : ValueTask.CompletedTask;
    }
}
