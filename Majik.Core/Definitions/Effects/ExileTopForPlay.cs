using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Rules 406, 611.2a. Exile the top cards of your library and let you play them for the given duration.</summary>
    public sealed record ExileTopForPlay(int Count) : EffectDef
    {
        public ExilePlayExpiry Expiry { get; init; } = ExilePlayExpiry.EndOfTurn;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Count is not (1 or 2)) return null;
            var source = $"new EffectDef.ExileTopForPlay({DefinitionLiterals.Number(Count)})";
            return Expiry switch
            {
                ExilePlayExpiry.EndOfTurn => source,
                ExilePlayExpiry.EndOfYourNextTurn => writer.Using("Majik.Core.Keywords",
                    source + " { Expiry = ExilePlayExpiry.EndOfYourNextTurn }"),
                _ => null,
            };
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var controller = context.Controller;
            var resolution = context.Resolution;
            var zones = ResolvingGame.Zones(resolution, null) ?? controller.Game?.Services.Zones
                ?? throw new InvalidOperationException("Exile needs the resolving game's zones.");
            var cards = controller.Zones.Library.GetCards().Take(Count).OfType<Card>().ToArray();
            await zones.MoveCardsToAsync(cards.Select(card => new Services.ZoneMove(card, ZoneType.Exile)).ToArray(),
                resolution).ConfigureAwait(false);
            foreach (var card in cards)
            {
                if (card.Zone != ZoneType.Exile) continue;
                ExilePlayPermission.GrantUntil(card, controller, PermittedCastPrice.ItsManaCost,
                    Expiry, ResolvingGame.EventBus(resolution, null));
            }
        }
    }
}
