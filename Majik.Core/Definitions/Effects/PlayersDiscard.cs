using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>The printed form of a discard's number (CR 107.3, 609.3, 701.9).</summary>
public enum DiscardAmount
{
    Fixed,
    AnnouncedX,
    Hand,
    AllCardsInHand,
}

public abstract partial record EffectDef
{
    /// <summary>"Target player discards two cards": each named player chooses cards of their own hand (CR 701.9a), in turn
    /// order, and the cards leave together (CR 101.4, 603.2c). <paramref name="UnlessKind"/> is "unless they discard a [kind]
    /// card" (CR 608.2d), only where two or more are to be discarded.</summary>
    public sealed record PlayersDiscard(Drawers Who, int Count, ObjectFilter? UnlessKind = null,
        DiscardAmount Amount = DiscardAmount.Fixed, bool AtRandom = false) : EffectDef
    {
        internal override int? TargetPlayerSlot => Who is Drawers.Target target ? target.Slot : null;

        internal override EffectDef? AboutTargetPlayer(int slot) => Who is Drawers.Target ? this with { Who = new Drawers.Target(slot) } : null;

        public int Count { get; } = Count >= 1 && (Amount == DiscardAmount.Fixed || Count == 1)
            ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

        public ObjectFilter? UnlessKind { get; } = UnlessKind is null || Amount == DiscardAmount.Fixed && !AtRandom
            ? StandsInFor(Count, UnlessKind) : throw new ArgumentException("The alternate discard needs a fixed choice.", nameof(UnlessKind));

        public DiscardAmount Amount { get; } = Amount is DiscardAmount.Fixed or DiscardAmount.AnnouncedX
            || !AtRandom && Amount is (DiscardAmount.Hand or DiscardAmount.AllCardsInHand)
            ? Amount : throw new ArgumentOutOfRangeException(nameof(Amount));

        internal bool IsWholeHand => Amount is DiscardAmount.Hand or DiscardAmount.AllCardsInHand;
        internal override bool ReadsAnnouncedX => Amount == DiscardAmount.AnnouncedX;
        internal override BotIntent Intent => Who is Drawers.You ? BotIntent.None : BotIntent.Discard;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets)
        {
            if (UnlessKind is not null || Amount != DiscardAmount.Fixed) return null;
            var who = Who switch
            {
                Drawers.Target when targets is [var target] => target.Description,
                Drawers.TriggeringPlayer => "that player",
                _ => null,
            };
            return who is null ? null : $"have {who} discard {CardCount.Words(Count, extended: true)}{(AtRandom ? " at random" : "")}";
        }

        internal override bool HasInstructionValue => UnlessKind is null;
        internal int EstimatedCount => IsWholeHand || ReadsAnnouncedX ? int.MaxValue : Count;

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            HasInstructionValue && worth.Recipient(Who) is { } recipient
                ? CreatureSacrificeActivationPolicy.PointsPerCard * DiscardWorth.For(worth.Actor, recipient, EstimatedCount)
                : 0;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            HasInstructionValue && Who is Drawers.Target && candidate is Player player
                ? CreatureSacrificeActivationPolicy.PointsPerCard * DiscardWorth.For(game.Self, player, EstimatedCount) : null;

        internal override bool? PrefersTiedTarget(Player proposed, Player current, int value)
        {
            var difference = proposed.Zones.Hand.Count.CompareTo(current.Zones.Hand.Count);
            return difference == 0 ? null : difference > 0;
        }

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            CreatureSacrificeActivationPolicy.PointsPerCard
                * (HasInstructionValue && Who is Drawers.Each each ? DiscardWorth.ForGroup(game, each.Group, EstimatedCount)
                    : Who is Drawers.You ? DiscardWorth.For(game.Self, game.Self, EstimatedCount) : 0);

        // One card of the kind may do instead (CR 608.2d), so only that one is sure to go.
        public override int HandOfTargetAfter(int cards) =>
            Who is not Drawers.Target || ReadsAnnouncedX ? cards
                : IsWholeHand ? 0 : Math.Max(0, cards - (UnlessKind is null ? Count : 1));

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var start = $"new EffectDef.PlayersDiscard({who}, {DefinitionLiterals.Number(Count)}";
            if (UnlessKind is not null) return writer.Filter(UnlessKind) is { } kind ? $"{start}, {kind})" : null;
            var amount = Amount == DiscardAmount.Fixed ? "" : $", Amount: DiscardAmount.{Amount}";
            return $"{start}{amount}{(AtRandom ? ", AtRandom: true" : "")})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = ReadsAnnouncedX ? context.X : Count;
            if (count <= 0) return;
            var rc = context.Resolution;
            var players = Who.Resolve(context);
            if (IsWholeHand)
            {
                DiscardChoice.Together(players.SelectMany(player => player.Zones.Hand.CardsView),
                    eventBus: ResolvingGame.EventBus(rc, null), source: context.SourceCard);
                return;
            }
            var rule = AtRandom ? new DiscardRule(count) { AtRandom = true } : RuleOf(count, UnlessKind);
            await DiscardChoice.EachAsync(rc, players, rule).ConfigureAwait(false);
        }
    }
}
