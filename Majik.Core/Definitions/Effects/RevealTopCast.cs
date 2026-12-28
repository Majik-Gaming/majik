using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

internal enum RevealTopCastLimit { CountedMaximum, BelowTriggeringSpell, OddCard }
internal enum RevealTopCastFallback { DrawIfStillOnTop, PutIntoHandIfNotCast, DrawIfNotCast }

public abstract partial record EffectDef
{
    /// <summary>CR 400.7, 608.2c, 608.2g–h, 701.20. Reveal one object, offer a free cast, then follow the
    /// printed continuation. A spell-value limit is judged for each cast way. A card-value test precedes that offer.</summary>
    [CastsWhileResolving]
    internal sealed record RevealTopCast(RevealTopCastLimit Limit, RevealTopCastFallback Fallback,
        QuantityDef? Maximum = null, bool MayPutLandTapped = false) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override TriggerOffer EventAmountNeeds => Limit == RevealTopCastLimit.BelowTriggeringSpell
            ? TriggerOffer.SpellManaValueAmount : Maximum?.EventAmountOffer ?? TriggerOffer.None;

        // CR 401.2, 704.5b. Forecast at most one draw without inspecting the face of the top card.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(probe.Controller, player) && (Fallback == RevealTopCastFallback.DrawIfNotCast
                || Fallback == RevealTopCastFallback.DrawIfStillOnTop && player.Zones.Library.Count > 0) ? 1 : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var maximum = Maximum?.SourceIn(writer);
            if (Maximum is not null && maximum is null) return null;
            var bound = maximum is null ? "" : $", {maximum}";
            var land = MayPutLandTapped ? ", MayPutLandTapped: true" : "";
            return $"new EffectDef.RevealTopCast(RevealTopCastLimit.{Limit}, RevealTopCastFallback.{Fallback}{bound}{land})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            if (you.HasLost) return;

            var resolution = context.Resolution;
            var library = you.Zones.Library;
            if (library.CardsView.Count == 0 || library.CardsView[0] is not Card card)
            {
                if (Fallback == RevealTopCastFallback.DrawIfNotCast)
                    await Fx.DrawCardsAsync(you, 1, resolution).ConfigureAwait(false);
                return;
            }

            var original = card.Ref;
            IReadOnlyList<ICard> revealed = [card];
            using var showing = RevealAndChoose.ShowLibraryCards(you, revealed, context.SourceName, reveals: true);
            if (you.HasLost) return;

            var price = Price(context, card);
            var cast = price is not null && StillInLibrary()
                && await new ResolvingCastOffer(you, price)
                    .FromLibraryAsync(resolution, revealed, showing, revealed: true).ConfigureAwait(false);
            if (cast || you.HasLost) return;

            // CR 305.4, 712.8a. This move neither uses a land play nor turns a modal card to its back face.
            if (MayPutLandTapped && StillInLibrary() && CurrentCharacteristics.HasType(card, CardType.Land)
                && !ZoneService.EntryIsProhibited(card, you))
            {
                var chosen = await resolution.Decisions.FromRevealedAsync(you, resolution.Game, revealed, revealed,
                    optional: true, "Put the revealed land onto the battlefield tapped", resolution.Ct).ConfigureAwait(false);
                if (you.HasLost) return;
                if (ReferenceEquals(chosen, card) && StillInLibrary())
                    await ZoneService.PutOntoBattlefieldAsync(
                        [new ZoneMove(card, ZoneType.Battlefield, you, EntersTapped: true) { ExpectedObject = original }],
                        resolution).ConfigureAwait(false);
            }

            if (you.HasLost) return;
            switch (Fallback)
            {
                case RevealTopCastFallback.DrawIfStillOnTop:
                    if (StillInLibrary() && library.CardsView.Count != 0 && ReferenceEquals(library.CardsView[0], card))
                        await Fx.DrawCardsAsync(you, 1, resolution).ConfigureAwait(false);
                    break;
                case RevealTopCastFallback.PutIntoHandIfNotCast:
                    if (StillInLibrary())
                        await LibrarySearch.MoveToHandAsync(resolution, you, revealed).ConfigureAwait(false);
                    break;
                case RevealTopCastFallback.DrawIfNotCast:
                    await Fx.DrawCardsAsync(you, 1, resolution).ConfigureAwait(false);
                    break;
            }

            bool StillInLibrary() => card.Ref == original && ReferenceEquals(card.HeldBy, library) && showing.Shows(card);
        }

        private EffectCast? Price(EffectContext context, Card card) => Limit switch
        {
            RevealTopCastLimit.CountedMaximum when Maximum is { } maximum => EffectCast.WithoutPayingUpTo(maximum.Evaluate(context)),
            RevealTopCastLimit.BelowTriggeringSpell when context.Resolution.TriggeringAmount is { } amount =>
                EffectCast.WithoutPaying(amount),
            RevealTopCastLimit.OddCard when SpellManaValue.Of(card) % 2 == 1 => EffectCast.WithoutPaying(),
            _ => null,
        };
    }
}
