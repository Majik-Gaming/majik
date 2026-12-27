using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.20a, 701.24d, 608.2c. "Reveal cards from the top of your library until you reveal (a number of)
    /// creature cards. Put those creature cards onto the battlefield, then shuffle the rest into your library": the
    /// creature cards enter at the same time and the library is shuffled once, also when nothing is revealed.</summary>
    /// <param name="Count">How many creature cards, read once as the instruction begins.</param>
    public sealed record RevealCreaturesToBattlefieldThenShuffle(QuantityDef Count) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        internal override BotIntent Intent => BotIntent.CheatIntoPlay;

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Count.SourceIn(writer) is { } count
            ? $"new EffectDef.RevealCreaturesToBattlefieldThenShuffle({count})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            if (you.HasLost) return;

            var wanted = Count.Evaluate(context);
            var revealed = new List<ICard>();
            var found = new List<Card>();
            if (wanted > 0)
            {
                var creature = new CostSpellFilter.Type(CardType.Creature);
                IReadOnlySet<ValueObjects.ManaColor>? colors = null;
                foreach (var card in you.Zones.Library.CardsView.OfType<Card>())
                {
                    // CR 111.7: a token in a library is about to stop existing and is no card.
                    if (card is Permanent { IsToken: true }) continue;
                    revealed.Add(card);
                    if (creature.Matches(card, ref colors)) found.Add(card);
                    if (found.Count == wanted) break;
                    colors = null;
                }
            }

            using (var showing = RevealAndChoose.ShowLibraryCards(you, revealed, context.SourceName, reveals: true))
            {
                // CR 614.17: a card that may not enter stays where it is and is shuffled with the rest.
                var entries = found.Where(card => showing.Shows(card) && !ZoneService.EntryIsProhibited(card, you))
                    .Select(card => new ZoneMove(card, ZoneType.Battlefield, you) { ExpectedObject = card.Ref })
                    .ToList();
                await ZoneService.PutOntoBattlefieldAsync(entries, context.Resolution).ConfigureAwait(false);
            }

            // CR 800.4a: a player who left during an entry choice has no library to shuffle.
            if (you.HasLost) return;
            LibraryShuffle.ShuffleLibrary(you, context.SourceName);
        }
    }
}
