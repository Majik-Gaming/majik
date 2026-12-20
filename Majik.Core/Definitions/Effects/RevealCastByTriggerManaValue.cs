using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 202.3e, 608.2g, 701.20. Reveal the firing's mana value in cards, offer one bounded free spell,
    /// then send the remaining original library objects to the bottom in random order.</summary>
    public sealed record RevealCastByTriggerManaValue : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.RevealCastByTriggerManaValue()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost || resolution.TriggeringAmount is not { } limit || limit <= 0) return;

            var library = you.Zones.Library;
            var revealed = library.CardsView.Take(limit).ToArray();
            if (revealed.Length == 0) return;

            var shown = revealed.ToDictionary<ICard, ICard, ObjectRef?>(card => card, card => (card as Card)?.Ref, ReferenceEqualityComparer.Instance);
            using var showing = RevealAndChoose.ShowLibraryCards(you, revealed, context.SourceName, reveals: true);
            if (!you.HasLost && resolution.Game is { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot })
            {
                var eligible = new Dictionary<ICard, EffectCast>(ReferenceEqualityComparer.Instance);
                foreach (var card in revealed)
                {
                    if (shown[card] is not { } original || !IsStillRevealed(card)) continue;
                    var offer = EffectCast.WithoutPayingFromRevealedLibrary(original, limit == int.MaxValue ? null : limit + 1);
                    if (whyNot(you, card, offer) is null) eligible.Add(card, offer);
                }

                if (eligible.Count > 0)
                {
                    var choice = await EffectQuestions.FromRevealedAsync(resolution.Decisions, you, resolution.Game,
                        revealed, [.. eligible.Keys], optional: true, "Cast without paying its mana cost", resolution.Ct).ConfigureAwait(false);
                    if (!you.HasLost && choice is { } chosen && eligible.TryGetValue(chosen, out var offer)
                        && IsStillRevealed(chosen) && whyNot(you, chosen, offer) is null)
                        await cast(you, chosen, offer, resolution.Ct).ConfigureAwait(false);
                }
            }

            LibraryBottom.PutInRandomOrder(you, revealed.Where(IsStillRevealed).ToArray());

            bool IsStillRevealed(ICard card) =>
                shown.TryGetValue(card, out var original) && original == (card as Card)?.Ref
                && card.Zone == ZoneType.Library && library.ContainsCard(card);
        }
    }
}
