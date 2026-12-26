using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum LookDestination { Hand, Graveyard, Top, Bottom }

    /// <summary>Look privately at a fixed number of cards, then fill the mandatory destinations in order with
    /// one distinct card per slot (CR 401.2, 608.2c, 609.3, 701.20e). The placements form one event.</summary>
    public sealed record LookAndDistribute(int Count, Seq<LookDestination> Destinations) : EffectDef
    {
        public const string HandQuestion = "Choose a card to put into your hand";

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.LookAndDistribute({DefinitionLiterals.Number(Count)}, Seq.Of({string.Join(", ",
                Destinations.Select(destination => $"EffectDef.LookDestination.{destination}"))}))";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var resolution = context.Resolution;
            var decisions = resolution.DecisionsOf(player);
            if (!StillPlaying()) return;
            using var looking = LookAtLibraryTop(context, Count, out var cards);
            if (looking is null) return;

            var originals = cards.ToDictionary<ICard, ICard, ObjectRef?>(card => card, card => (card as Card)?.Ref, ReferenceEqualityComparer.Instance);
            var remaining = cards.ToList();
            var moves = new List<ZoneMove>();
            var top = new List<ICard>();
            var bottom = new List<ICard>();
            foreach (var destination in Destinations)
            {
                remaining.RemoveAll(card => !IsOriginal(card));
                if (remaining.Count == 0) break;
                var offered = remaining.ToArray();
                var picked = offered.Length == 1 ? offered[0]
                    : await ChooseLookedAtLibraryCard(context, offered, offered, Question(destination), mayDecline: false)
                        .ConfigureAwait(false);
                resolution.Ct.ThrowIfCancellationRequested();
                if (!StillPlaying()) return;

                // An answer can outlive the object it named. Fill the slot from the surviving looked-at objects.
                if (picked is null || !remaining.Contains(picked) || !IsOriginal(picked))
                    picked = remaining.FirstOrDefault(IsOriginal);
                if (picked is null) break;
                remaining.Remove(picked);

                switch (destination)
                {
                    case LookDestination.Hand:
                    case LookDestination.Graveyard:
                        moves.Add(new ZoneMove(picked, destination == LookDestination.Hand ? ZoneType.Hand : ZoneType.Graveyard)
                            { ExpectedObject = originals[picked] });
                        break;
                    case LookDestination.Top:
                        top.Add(picked);
                        break;
                    case LookDestination.Bottom:
                        bottom.Add(picked);
                        break;
                }
            }

            if (ZoneServiceRegistry.Get(player) is { } zones)
                await zones.MoveCardsToAsync(moves, resolution, ArrangeLibrary).ConfigureAwait(false);
            else
            {
                ArrangeLibrary();
                ZoneService.MoveNonbattlefieldCards(moves);
            }

            bool StillPlaying() => player.IsInGame && (decisions is null || decisions.IsSeated(player));
            bool IsOriginal(ICard card) => looking.Shows(card) && (card as Card)?.Ref == originals[card];

            void ArrangeLibrary()
            {
                if (!StillPlaying()) return;
                top.RemoveAll(card => !IsOriginal(card));
                bottom.RemoveAll(card => !IsOriginal(card));
                ScryAction.Arrange(player, top, bottom);
            }
        }

        private static string Question(LookDestination destination) => destination switch
        {
            LookDestination.Hand => HandQuestion,
            LookDestination.Graveyard => "Choose a card to put into your graveyard",
            LookDestination.Top => "Choose a card to put on top of your library",
            LookDestination.Bottom => "Choose a card to put on the bottom of your library",
            _ => throw new ArgumentOutOfRangeException(nameof(destination)),
        };
    }
}
