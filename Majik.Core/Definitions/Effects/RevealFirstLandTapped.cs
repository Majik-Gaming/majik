using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Reveal through the first land, put it onto the battlefield tapped, and randomize the other revealed
    /// cards onto the bottom. If there is no land, all the revealed cards go to the bottom (CR 110.5b, 401.4, 608.2c,
    /// 609.3, 701.20a).</summary>
    public sealed record RevealFirstLandTapped : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Ramp;

        internal override string? SourceIn(DefinitionSourceWriter writer) => "new EffectDef.RevealFirstLandTapped()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var library = player.Zones.Library;
            if (library.CardsView.Count == 0) return;

            List<(ICard Card, ObjectRef? Object)> rest = [];
            ICard? land = null;
            foreach (var card in library.CardsView)
            {
                if (CurrentTypes.HasType(card, CardType.Land))
                {
                    land = card;
                    break;
                }
                rest.Add((card, (card as Card)?.Ref));
            }

            var landObject = (land as Card)?.Ref;
            List<ICard> revealed = [.. rest.Select(card => card.Card)];
            if (land is not null) revealed.Add(land);
            using var showing = RevealAndChoose.ShowLibraryCards(player, revealed, context.SourceName, reveals: true);

            if (land is { Zone: ZoneType.Library } && (land as Card)?.Ref == landObject && library.ContainsCard(land))
                await ZoneService.PutOntoBattlefieldAsync(land, player, context.Resolution, tapped: true).ConfigureAwait(false);

            LibraryBottom.PutInRandomOrder(player,
                [.. rest.Where(card => (card.Card as Card)?.Ref == card.Object).Select(card => card.Card)]);
        }
    }
}
