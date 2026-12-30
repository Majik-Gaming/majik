using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may reveal a sorcery card you own from outside the game and put it into your hand" (CR 400.11b,
    /// 608.2d, 701.20a). The controller takes one card of <paramref name="Quality"/>, any card when there is none, from
    /// their sideboard, or with <paramref name="OrFaceUpExile"/> from their face-up cards in exile too (CR 406.3). A
    /// Commander game brings in nothing from outside (CR 903.11).</summary>
    public sealed record TakeFromOutsideTheGame(
        CostSpellFilter? Quality, bool Optional, bool Reveals, bool OrFaceUpExile = false) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Tutor;

        internal override WishTutorEffect OnlyTakesFromOutside => Wish();

        /// <summary>The cards this may take, as the chooser is asked for them.</summary>
        internal WishTutorEffect Wish() => new(
            card => Quality is null || CardKindPhrase.Matches(Quality, card),
            (Quality is null ? "a card" : CardKindPhrase.Print(Quality) + " card")
                + (OrFaceUpExile ? " you own from outside the game or face up in exile" : " you own from outside the game"),
            BotIntent.Tutor, OrFaceUpExile, Reveals, Optional);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            if (you.HasLost) return;
            var resolution = context.Resolution;
            await Wish().ResolveAsync(you, resolution.DecisionsOf(you), resolution.Game, resolution.Ct).ConfigureAwait(false);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var quality = Quality is null ? "null" : CardKindPhrase.SourceIn(Quality, writer);
            if (quality is null) return null;
            var exile = OrFaceUpExile ? ", OrFaceUpExile: true" : "";
            return $"new EffectDef.TakeFromOutsideTheGame({quality}, Optional: {(Optional ? "true" : "false")}, "
                + $"Reveals: {(Reveals ? "true" : "false")}{exile})";
        }
    }
}
