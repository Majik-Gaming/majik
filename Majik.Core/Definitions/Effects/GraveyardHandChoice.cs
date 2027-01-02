using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>A choice made at resolution from the controller's graveyard (CR 404.2, 608.2d).
    /// A second kind requires a different card if possible. "Up to" sets the minimum to zero.</summary>
    public sealed record GraveyardHandChoice(CostSpellFilter Kind)
    {
        public bool Optional { get; init; }
        public int UpTo { get; init; }
        public CostSpellFilter? SecondKind { get; init; }
        public CardNounStyle NounStyle { get; init; }

        internal string? SourceIn(DefinitionSourceWriter writer)
        {
            if (CardKindPhrase.SourceIn(Kind, writer) is not { } kind) return null;
            var fields = new List<string>();
            if (Optional) fields.Add("Optional = true");
            if (UpTo > 0) fields.Add($"UpTo = {DefinitionLiterals.Number(UpTo)}");
            if (SecondKind is not null)
            {
                if (CardKindPhrase.SourceIn(SecondKind, writer) is not { } second) return null;
                fields.Add($"SecondKind = {second}");
            }
            if (NounStyle != CardNounStyle.Shared)
                fields.Add(writer.Using("Majik.Core.CardText", $"NounStyle = CardNounStyle.{NounStyle}"));
            var more = fields.Count == 0 ? "" : $" {{ {string.Join(", ", fields)} }}";
            return $"new EffectDef.GraveyardHandChoice({kind}){more}";
        }

        internal async ValueTask<IReadOnlyList<ICard>> Choose(EffectContext context, IReadOnlyList<ICard> cards)
        {
            var label = $"{context.SourceName}: return cards from your graveyard to your hand";
            if (UpTo > 0)
                return await PublicHandSelection.ChooseUpTo(context, cards, Kind, UpTo, label).ConfigureAwait(false);
            if (SecondKind is not { } second)
            {
                var only = await PublicHandSelection.ChooseOne(context, cards, Kind, Optional, label, fromGraveyard: true).ConfigureAwait(false);
                return only is null ? [] : [only];
            }

            // CR 609.3: do as much as possible. If exactly one card can fill the second role,
            // reserve it when another card can fill the first. One pass suffices to find each singleton.
            ICard? soleSecond = null;
            var secondCount = 0;
            foreach (var card in cards)
            {
                if (!CardKindPhrase.Matches(second, card)) continue;
                soleSecond = card;
                if (++secondCount == 2) break;
            }
            var reserve = secondCount == 1 && cards.Any(card => !ReferenceEquals(card, soleSecond)
                && CardKindPhrase.Matches(Kind, card)) ? soleSecond : null;
            var held = HeldChoiceCards.Capture(cards);
            var first = await PublicHandSelection.ChooseOne(context, cards, Kind, false,
                $"{context.SourceName}: return {HandSelectionWords.PrintNoun(Kind, CardNounStyle.Shared)}",
                card => !ReferenceEquals(card, reserve), fromGraveyard: true).ConfigureAwait(false);
            var other = await PublicHandSelection.ChooseOne(context, held.StillHere(), second, false,
                $"{context.SourceName}: return {HandSelectionWords.PrintNoun(second, CardNounStyle.Shared)}",
                card => !ReferenceEquals(card, first), fromGraveyard: true).ConfigureAwait(false);
            if (first is not null && !held.StillHere().Contains(first)) first = null;
            if (first is null) return other is null ? [] : [other];
            return other is null ? [first] : [first, other];
        }
    }
}
