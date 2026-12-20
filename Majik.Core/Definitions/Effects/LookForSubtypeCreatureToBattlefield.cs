using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Privately look at the top cards, optionally put one creature of the named subtype onto the
    /// battlefield, then bottom the remaining looked-at objects randomly (CR 400.7, 401.4, 608.2c, 701.20).</summary>
    public sealed record LookForSubtypeCreatureToBattlefield(int Count, CardSubtype Subtype) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CheatIntoPlay;

        internal override string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.Cards.Types",
            $"new EffectDef.LookForSubtypeCreatureToBattlefield({DefinitionLiterals.Number(Count)}, CardSubtype.{Subtype})");

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var library = player.Zones.Library;
            var cards = library.CardsView.Take(Count).ToArray();
            if (cards.Length == 0) return;

            var lookedAt = cards.Select(card => (card as Card)?.Ref).ToArray();
            var eligible = cards.Where(card =>
                CurrentTypes.HasType(card, CardType.Creature) && CurrentTypes.HasSubtype(card, Subtype)
                && !ZoneService.EntryIsProhibited(card, player)).ToArray();
            var picked = await ChooseLookedAtLibraryCard(context, cards, eligible,
                $"Put a {Subtype} creature card onto the battlefield").ConfigureAwait(false);
            if (!player.IsInGame) return;
            if (picked is not null && Array.IndexOf(cards, picked) is >= 0 and var index
                && IsStillThere(picked, index) && library.ContainsCard(picked))
                await ZoneService.PutOntoBattlefieldAsync(picked, player, context.Resolution).ConfigureAwait(false);

            // A canceled entry leaves the same looked-at object in the library (CR 400.7, 608.2c).
            LibraryBottom.PutInRandomOrder(player, cards.Where((card, i) => IsStillThere(card, i)).ToArray());

            bool IsStillThere(ICard card, int index) => card.Zone == ZoneType.Library
                && (lookedAt[index] is not { } reference || card is Card current && TrackedObject.StillNames(current, reference));
        }
    }
}
