using Majik.Core.CardText;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>As this resolves, its controller chooses cards from their hand to discard (CR 608.2c–d, 701.9a–b).</summary>
    public sealed record Discard : ResultAction
    {
        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            -worth.ForController(CreatureSacrificeActivationPolicy.PointsPerCard * 2 / 3);

        /// <summary>A card given up costs most of what a drawn one is worth: the least useful card in hand goes.</summary>
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            UpTo ? base.ModeWorth(view) : -0.75 * (UnlessKind is null ? Count : 1);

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

        /// <summary>The resolving player may discard fewer, including none (CR 608.2d).</summary>
        public bool UpTo { get; init; }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var start = $"new EffectDef.Discard({DefinitionLiterals.Number(Count)})";
            var optional = UpTo ? "UpTo = true" : "";
            if (UnlessKind is null) return UpTo ? $"{start} {{ {optional} }}" : start;
            if (writer.Filter(UnlessKind) is not { } kind) return null;
            return $"{start} {{ UnlessKind = {kind}{(UpTo ? $", {optional}" : "")} }}";
        }

        internal override async ValueTask Resolve(EffectContext context) =>
            await DiscardChoice.DiscardAsync(context.Resolution, context.Controller, RuleOf(Count, UnlessKind, UpTo))
                .ConfigureAwait(false);

        internal override async ValueTask<ActionResult> ResolveAction(EffectContext context, WhenYouDo? reflexive = null)
        {
            var rule = RuleOf(Count, UnlessKind, UpTo);
            if (reflexive is not null && context.SourceCard is { } source)
                rule = new DiscardRule.ForReflexive(rule.Count, reflexive, source)
                {
                    UpTo = rule.UpTo,
                    InsteadKind = rule.InsteadKind,
                    InsteadPrompt = rule.InsteadPrompt,
                };
            var discarded = await DiscardChoice.DiscardAsync(context.Resolution, context.Controller, rule)
                .ConfigureAwait(false);
            return new ActionResult(discarded.Count, discarded);
        }
    }

    private static ObjectFilter? StandsInFor(int count, ObjectFilter? kind) =>
        kind is null || count > 1 ? kind
            : throw new ArgumentException("One card cannot stand in for one card (CR 608.2d).", nameof(kind));

    /// <summary>What a discard of <paramref name="count"/> cards asks, with <paramref name="unless"/> as the way out: a card
    /// in hand is judged as a cost that discards such a card judges it (CR 109.2a).</summary>
    private static DiscardRule RuleOf(int count, ObjectFilter? unless, bool upTo = false)
    {
        if (unless is null) return new DiscardRule(count) { UpTo = upTo };
        var words = DiscardKind.Words(unless) ?? "a card of that kind";
        return new DiscardRule(count)
        {
            UpTo = upTo,
            InsteadKind = card => card is Card held
                && LiveDefinition.Matches(unless, new LiveScope(null, held.Owner, null), held),
            InsteadPrompt = $"Choose {words} to discard, or choose none to discard {CardCount.Words(count) ?? $"{count} cards"}",
        };
    }
}
