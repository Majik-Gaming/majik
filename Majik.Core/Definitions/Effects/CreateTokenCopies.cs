using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Create tokens with an object's copiable values as the instruction resolves (CR 608.2b, 707.2), with the
    /// instruction's exceptions (CR 707.9). The tokens are created at once (CR 111.1, 614.16).</summary>
    internal sealed record CreateTokenCopies(CopiedObject Of, QuantityDef Count, CopyExceptionsDef? Except = null) : EffectDef
    {
        internal CopyCreator? Creator { get; init; }

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer is var offer && offer != TriggerOffer.None
            ? TriggerOffer.NewToken | offer : TriggerOffer.None;

        internal override BotIntent Intent => BotIntent.Token;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.TokenCopies(this);
        internal override (CreateTokenCopies Copies, bool Exiles)? DescribeTokenCopies() => (this, false);

        internal override string? SelfWords => Of.SelfWords;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "create a token copy";

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Count.SourceIn(writer) is { } count
            ? $"new EffectDef.CreateTokenCopies({Of.SourceIn(writer)}, {count}"
                + $"{(Except is null ? "" : $", {Except.SourceIn(writer)}")})"
                + (Creator is null ? "" : $" {{ Creator = {Creator.SourceIn(writer)} }}")
            : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Of.Resolve(context) is not { } resolved) return;
            var (original, referred) = resolved;
            var count = Count.Evaluate(context);
            if (count <= 0) return;
            if (Creator is null or { Kind: CopyCreatorKind.You })
            {
                await TokenFactory.CreateCopiesAsync(original, context.Controller, context.Resolution, count: count,
                    except: Except?.ToExceptions(), sourceObject: referred).ConfigureAwait(false);
                return;
            }

            var controller = referred is { } named ? ObjectViews.BattlefieldController(original, named) : original.Controller;
            await TokenFactory.CreateCopiesForPlayersAsync(CopyEffects.CopiableValuesOf(original, Except?.ToExceptions(), referred),
                Creator.Resolve(context, controller), count, context.Resolution).ConfigureAwait(false);
        }

        internal ValueTask Create(EffectContext context, CopyEffects.Snapshot copied, Player? originalController)
        {
            var count = Count.Evaluate(context);
            return TokenFactory.CreateCopiesForPlayersAsync(copied,
                Creator?.Resolve(context, originalController) ?? [context.Controller], count, context.Resolution);
        }
    }
}
