using Majik.Core.CardText;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>As this resolves, its controller chooses cards from their hand to discard (CR 608.2c–d, 701.9a–b).</summary>
    public sealed record Discard : EffectDef
    {
        public Discard(int count)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
            Count = count;
        }

        public int Count { get; }

        /// <summary>"Unless you discard a [kind] card" (CR 608.2d): the player may discard one card of this kind instead.
        /// Only where two or more are to be discarded.</summary>
        public ObjectFilter? UnlessKind
        {
            get;
            init => field = StandsInFor(Count, value);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var start = $"new EffectDef.Discard({DefinitionLiterals.Number(Count)})";
            if (UnlessKind is null) return start;
            return writer.Filter(UnlessKind) is { } kind ? $"{start} {{ UnlessKind = {kind} }}" : null;
        }

        internal override async ValueTask Resolve(EffectContext context) =>
            await DiscardChoice.DiscardAsync(context.Resolution, context.Controller, RuleOf(Count, UnlessKind))
                .ConfigureAwait(false);
    }

    private static ObjectFilter? StandsInFor(int count, ObjectFilter? kind) =>
        kind is null || count > 1 ? kind
            : throw new ArgumentException("One card cannot stand in for one card (CR 608.2d).", nameof(kind));

    /// <summary>What a discard of <paramref name="count"/> cards asks, with <paramref name="unless"/> as the way out: a card
    /// in hand is judged as a cost that discards such a card judges it (CR 109.2a).</summary>
    private static DiscardRule RuleOf(int count, ObjectFilter? unless)
    {
        if (unless is null) return new DiscardRule(count);
        var words = DiscardKind.Words(unless) ?? "a card of that kind";
        return new DiscardRule(count)
        {
            InsteadKind = card => card is Card held
                && LiveDefinition.Matches(unless, new LiveScope(null, held.Owner, null), held),
            InsteadPrompt = $"Choose {words} to discard, or choose none to discard {CardCount.Words(count) ?? $"{count} cards"}",
        };
    }
}
