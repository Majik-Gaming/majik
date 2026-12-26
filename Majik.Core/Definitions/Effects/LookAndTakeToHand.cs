using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Look at the top cards of your library, optionally reveal one that <paramref name="What"/> describes and
    /// put it into your hand, then put the rest on the bottom in a random order (CR 401.4, 608.2c, 701.20). It is not a
    /// draw (CR 121.1), and a library shorter than <paramref name="Count"/> gives what it has (CR 104.3c).</summary>
    public sealed record LookAndTakeToHand(int Count, CostSpellFilter What) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            SourceOf(What, writer) is { } what
                ? $"new EffectDef.LookAndTakeToHand({DefinitionLiterals.Number(Count)}, {what})"
                : null;

        private static string? SourceOf(CostSpellFilter filter, DefinitionSourceWriter writer) => filter switch
        {
            CostSpellFilter.Type type => writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Type(CardType.{type.Value})"),
            CostSpellFilter.Subtype subtype =>
                writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Subtype(CardSubtype.{subtype.Value})"),
            CostSpellFilter.Either { UsesAnd: false } either
                when SourceOf(either.Left, writer) is { } left && SourceOf(either.Right, writer) is { } right =>
                $"new CostSpellFilter.Either({left}, {right}, UsesAnd: false)",
            _ => null,
        };

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            using var looking = LookAtLibraryTop(context, Count, out var cards);
            if (looking is null) return;
            var eligible = cards.Where(Matches).ToArray();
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

            bool Matches(ICard card)
            {
                IReadOnlySet<ManaColor>? colors = null;
                return What.Matches(card, ref colors);
            }
        }
    }

    private static HiddenZoneReveals.Scope? LookAtLibraryTop(EffectContext context, int count, out ICard[] cards)
    {
        var player = context.Controller;
        cards = player.Zones.Library.CardsView.Take(count).ToArray();
        return cards.Length == 0 ? null : RevealAndChoose.ShowLibraryCards(player, cards, context.SourceName, reveals: false);
    }
}
