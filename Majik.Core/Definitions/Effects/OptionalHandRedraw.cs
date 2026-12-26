using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Each player may discard their hand and draw a fixed number of cards (CR 101.4, 608.2e, 121.2c).
    /// Discarding and drawing are one option, so a player who can't make all of the draws is not offered it (CR 121.2b, 121.3).</summary>
    public sealed record OptionalHandRedraw(int Count) : EffectDef
    {
        public int Count { get; } = Count > 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

        internal override BotIntent Intent => BotIntent.Discard | BotIntent.Draw;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.OptionalHandRedraw({DefinitionLiterals.Number(Count)})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var rc = context.Resolution;
            var cards = Count == 1 ? "a card" : $"{Count} cards";
            var question = $"Discard your entire hand to draw {cards}?";
            var answers = await EachPlayer.ChooseAsync<bool>(rc, EachPlayer.Of(rc), (player, earlier) =>
            {
                if (!Fx.MayChooseToDraw(player, Count)) return null;
                // CR 101.4a–b: these are public yes/no answers. No cards are chosen or shown.
                var prior = string.Join(" ", earlier.Where(answer => !answer.Player.HasLost).Select(answer =>
                    $"{answer.Player.Name} {(answer.Answer ? "accepted" : "declined")}."));
                var prompt = prior.Length == 0 ? question : $"{question} {prior}";
                return new YesNo(player, new DecisionContext(DecisionReason.May, prompt)
                {
                    View = rc.Game?.AsSeenBy(player).ForHandRedraw(Count),
                    Source = context.SourceCard,
                    Intent = Intent,
                });
            }).ConfigureAwait(false);

            // CR 614.6, 800.4a: accepting determines who redraws, even with an empty hand
            // or a replaced discard. A departed player cannot take part.
            DiscardChoice.Together(answers.Where(answer => answer.Answer && !answer.Player.HasLost)
                .SelectMany(answer => answer.Player.Zones.Hand.GetCards()),
                eventBus: ResolvingGame.EventBus(rc, null), source: context.SourceCard);

            foreach (var (player, accepted) in answers)
                if (accepted && !player.HasLost)
                    await Fx.DrawCardsAsync(player, Count, rc).ConfigureAwait(false);
        }
    }
}
