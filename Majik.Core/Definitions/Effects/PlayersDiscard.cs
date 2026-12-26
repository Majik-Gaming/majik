using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Target player discards two cards": each named player chooses cards of their own hand (CR 701.9a), in turn
    /// order, and the cards leave together (CR 101.4, 603.2c). <paramref name="UnlessKind"/> is "unless they discard a [kind]
    /// card" (CR 608.2d), only where two or more are to be discarded.</summary>
    public sealed record PlayersDiscard(Drawers Who, int Count, ObjectFilter? UnlessKind = null) : EffectDef
    {
        public int Count { get; } = Count >= 1 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

        public ObjectFilter? UnlessKind { get; } = StandsInFor(Count, UnlessKind);

        internal override BotIntent Intent => BotIntent.Discard;

        // One card of the kind may do instead (CR 608.2d), so only that one is sure to go.
        public override int HandOfTargetAfter(int cards) =>
            Who is Drawers.Target ? Math.Max(0, cards - (UnlessKind is null ? Count : 1)) : cards;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var start = $"new EffectDef.PlayersDiscard({who}, {DefinitionLiterals.Number(Count)}";
            if (UnlessKind is null) return start + ")";
            return writer.Filter(UnlessKind) is { } kind ? $"{start}, {kind})" : null;
        }

        internal override async ValueTask Resolve(EffectContext context) =>
            await DiscardChoice.EachAsync(context.Resolution, Who.Resolve(context), RuleOf(Count, UnlessKind))
                .ConfigureAwait(false);
    }
}
