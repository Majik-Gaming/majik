using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Look at the top cards of your library, optionally reveal one that <paramref name="What"/> describes and
    /// put it into your hand, then put the rest on the bottom in a random order (CR 401.4, 608.2c, 701.20). It is not a
    /// draw (CR 121.1), and a library shorter than <paramref name="Count"/> gives what it has (CR 104.3c).</summary>
    public sealed record LookAndTakeToHand(int Count, CostSpellFilter What) : EffectDef
    {
        /// <summary>"Reveal the top four cards of your library ... Put the rest into your graveyard": every card is shown
        /// to all players (CR 701.20a), the one taken goes to hand and the others to the graveyard, together.</summary>
        public bool Reveals { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            CardKindPhrase.SourceIn(What, writer) is { } what
                ? $"new EffectDef.LookAndTakeToHand({DefinitionLiterals.Number(Count)}, {what})"
                    + (Reveals ? " { Reveals = true }" : "")
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            if (Reveals)
            {
                await RevealAndChoose.RevealTopAndChooseAsync(context.Resolution, player, Count,
                    card => CardKindPhrase.Matches(What, card), optional: true,
                    $"Put {CardKindPhrase.Print(What)} card into your hand", ZoneType.Hand, ZoneType.Graveyard,
                    context.SourceName is { Length: > 0 } source ? source : "Reveal", reveals: true).ConfigureAwait(false);
                return;
            }

            using var looking = LookAtLibraryTop(context, Count, out var cards);
            if (looking is null) return;
            var eligible = cards.Where(card => CardKindPhrase.Matches(What, card)).ToArray();
            var picked = await ChooseLookedAtLibraryCard(context, cards, eligible,
                $"Reveal {LookAndTakePhrase.Kind(What)} card").ConfigureAwait(false);
            // CR 800.4a: a player who left the game during the choice is moved nothing.
            if (player.HasLost) return;

            // CR 400.7: only the object looked at is revealed and moved.
            if (picked is not null && looking.Shows(picked))
            {
                LibrarySearch.PublishRevealIfRequested(player, picked, context.SourceName);
                if (looking.Shows(picked))
                {
                    if (ZoneServiceRegistry.Get(player) is { } zones)
                        await zones.MoveCardsToAsync([new ZoneMove(picked, ZoneType.Hand)], context.Resolution)
                            .ConfigureAwait(false);
                    else
                        ZoneService.MoveNonbattlefieldCards([picked], ZoneType.Hand);
                }
            }
            LibraryBottom.PutInRandomOrder(player, cards.Where(card => !ReferenceEquals(card, picked)), looking);
        }
    }

    private static HiddenZoneReveals.Scope? LookAtLibraryTop(EffectContext context, int count, out ICard[] cards)
    {
        var player = context.Controller;
        cards = player.Zones.Library.CardsView.Take(count).ToArray();
        return cards.Length == 0 ? null : RevealAndChoose.ShowLibraryCards(player, cards, context.SourceName, reveals: false);
    }
}
