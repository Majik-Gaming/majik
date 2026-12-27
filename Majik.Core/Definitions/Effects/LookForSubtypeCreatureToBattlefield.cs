using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Privately look at the top cards, optionally put one creature of any named creature subtype onto the
    /// battlefield, then bottom the remaining looked-at objects randomly (CR 400.7, 401.4, 608.2c, 701.20e, 702.73a).</summary>
    public sealed record LookForSubtypeCreatureToBattlefield(int Count, Seq<CardSubtype> Subtypes) : EffectDef
    {
        public Seq<CardSubtype> Subtypes { get; } = Subtypes.Count > 0 && Subtypes.All(SubtypeClasses.Creatures.Contains)
            ? Subtypes
            : throw new ArgumentException("At least one creature subtype is required.", nameof(Subtypes));

        public LookForSubtypeCreatureToBattlefield(int Count, CardSubtype Subtype) : this(Count, Seq.Of(Subtype)) { }

        private static readonly LibraryDistributionPick BattlefieldPick = new(Bottom: false, []) { ToBattlefield = true };

        internal override BotIntent Intent => BotIntent.CheatIntoPlay;

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var subtypes = Subtypes.Count == 1 ? $"CardSubtype.{Subtypes[0]}"
                : $"Seq.Of({string.Join(", ", Subtypes.Select(subtype => $"CardSubtype.{subtype}"))})";
            return writer.Using("Majik.Core.Cards.Types",
                $"new EffectDef.LookForSubtypeCreatureToBattlefield({DefinitionLiterals.Number(Count)}, {subtypes})");
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var library = player.Zones.Library;
            var cards = library.CardsView.Take(Count).ToArray();
            if (cards.Length == 0) return;

            using var looking = RevealAndChoose.ShowLibraryCards(player, cards, context.SourceName, reveals: false);
            var eligible = cards.Where(card => CurrentCharacteristics.HasType(card, CardType.Creature)
                && MatchesSubtype(card) && !ZoneService.EntryIsProhibited(card, player)).ToArray();
            var kind = Subtypes.Count == 1 ? $"a {Subtypes[0]}" : LookForSubtypeCreaturePhrase.Kind(Subtypes);
            var label = $"Put {kind} creature card onto the battlefield";
            var picked = await ChooseLookedAtLibraryCard(context, cards, eligible, label,
                distribution: Subtypes.Count > 1 ? BattlefieldPick : null).ConfigureAwait(false);
            if (!player.IsInGame) return;
            if (picked is not null && looking.Shows(picked) && library.ContainsCard(picked))
                await ZoneService.PutOntoBattlefieldAsync(picked, player, context.Resolution).ConfigureAwait(false);

            // A canceled entry leaves the same looked-at object in the library (CR 400.7, 608.2c).
            LibraryBottom.PutInRandomOrder(player, cards, looking);
        }

        private bool MatchesSubtype(ICard card)
        {
            for (var i = 0; i < Subtypes.Count; i++)
                if (CurrentCharacteristics.HasSubtype(card, Subtypes[i])) return true;
            return false;
        }
    }
}
