using Majik.Core.Abilities;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum RedrawDiscard
    {
        AnyNumber,
        WholeHand,
        OptionalWholeHand,
    }

    /// <summary>Discards cards together, then draws one by one (CR 121.2, 608.2c, 701.9a). A null draw amount uses
    /// the number actually discarded, including a discard redirected to another zone (CR 614.6). "If you do" checks
    /// the choice to discard the hand, which can be empty (CR 118.12).</summary>
    public sealed record DiscardThenDrawThatMany(
        RedrawDiscard Selection = RedrawDiscard.AnyNumber, QuantityDef? DrawCount = null, bool SaysEqual = false) : EffectDef
    {
        internal override BotIntent Intent => Selection == RedrawDiscard.AnyNumber
            ? BotIntent.CardAdvantage : BotIntent.Discard | BotIntent.Draw;

        internal override bool HasChapterGame => Selection == RedrawDiscard.AnyNumber;

        internal override TriggerOffer EventAmountNeeds => DrawCount?.EventAmountOffer ?? TriggerOffer.None;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player)
        {
            if (Selection == RedrawDiscard.OptionalWholeHand || !ReferenceEquals(player, probe.Controller)) return 0;
            return DrawCount is { } amount ? Math.Max(0, amount.Evaluate(probe.Context()))
                : Math.Max(0, player.Zones.Hand.Count
                    - (probe.Source.Zone == ZoneType.Hand && ReferenceEquals(probe.Source.Owner, player) ? 1 : 0));
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Selection == RedrawDiscard.AnyNumber) return "new EffectDef.DiscardThenDrawThatMany()";
            var amount = DrawCount?.SourceIn(writer);
            if (DrawCount is not null && amount is null) return null;
            return $"new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.{Selection}"
                + (amount is not null ? $", {amount}" : SaysEqual ? ", SaysEqual: true" : "") + ")";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            var rc = context.Resolution;
            if (Selection == RedrawDiscard.OptionalWholeHand)
            {
                // Only the discard is optional (CR 118.12). The draw may still be prevented or replaced.
                var count = DrawCount?.Evaluate(context) ?? player.Zones.Hand.Count;
                var prompt = DrawCount is null ? "Discard your entire hand to draw that many cards?"
                    : count == 1 ? "Discard your entire hand to draw a card?"
                    : $"Discard your entire hand to draw {count} cards?";
                var question = new YesNo(player, new DecisionContext(DecisionReason.May, prompt)
                {
                    View = rc.Game?.AsSeenBy(player).ForHandRedraw(count),
                    Source = context.SourceCard,
                    Intent = Intent,
                });
                if (!await rc.Decisions.Ask(question, rc.Ct).ConfigureAwait(false) || player.HasLost) return;
            }

            var discarded = Selection == RedrawDiscard.AnyNumber
                ? (await DiscardChoice.DiscardAsync(rc, player, new DiscardRule(player.Zones.Hand.Count)
                {
                    UpTo = true,
                    Redraws = true,
                    Prompt = "Choose a card to discard, or none to stop",
                }).ConfigureAwait(false)).Count
                : DiscardChoice.Together(player.Zones.Hand.CardsView, asCost: Selection == RedrawDiscard.OptionalWholeHand,
                    eventBus: ResolvingGame.EventBus(rc, null), source: context.SourceCard);
            await Fx.DrawCardsAsync(player, DrawCount?.Evaluate(context) ?? discarded, rc).ConfigureAwait(false);
        }
    }
}
