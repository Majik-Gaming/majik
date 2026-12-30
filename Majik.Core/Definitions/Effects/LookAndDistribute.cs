using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum LookDestination { Hand, Graveyard, Top, Bottom, ExileForPlay }

    public enum LookRemainder { Stay, ChosenBottom, RandomBottom, Exile }

    /// <summary>Look privately at a fixed number of cards, then fill the mandatory destinations in order with
    /// one distinct card per slot (CR 401.2, 608.2c, 609.3, 701.20e). The placements form one event.</summary>
    public sealed record LookAndDistribute(int Count, Seq<LookDestination> Destinations) : EffectDef
    {
        public LookRemainder Remainder { get; init; }

        /// <summary>Each destination is a "may": the player can leave it empty.</summary>
        public bool MayDecline { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var source = $"new EffectDef.LookAndDistribute({DefinitionLiterals.Number(Count)}, Seq.Of({string.Join(", ",
                Destinations.Select(destination => $"EffectDef.LookDestination.{destination}"))}))";
            string[] also =
            [
                .. Remainder == LookRemainder.Stay ? [] : new[] { $"Remainder = EffectDef.LookRemainder.{Remainder}" },
                .. MayDecline ? new[] { "MayDecline = true" } : [],
            ];
            return also.Length == 0 ? source : source + $" {{ {string.Join(", ", also)} }}";
        }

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
            Card? exiled = null;
            // A short library fills the earlier instructions first (CR 609.3).
            var reserveExile = cards.Length >= Destinations.Count && Destinations.Contains(LookDestination.ExileForPlay);
            for (var slot = 0; slot < Destinations.Count; slot++)
            {
                var destination = Destinations[slot];
                remaining.RemoveAll(card => !IsOriginal(card));
                if (remaining.Count == 0) break;
                var offered = remaining.ToArray();
                var picked = offered.Length == 1 && !MayDecline ? offered[0]
                    : await ChooseAsync(destination, offered, reserveExile && remaining.Count >= Destinations.Count - slot)
                        .ConfigureAwait(false);
                resolution.Ct.ThrowIfCancellationRequested();
                if (!StillPlaying()) return;

                // An answer can outlive the object it named. Fill the slot from the surviving looked-at objects.
                if (picked is null && MayDecline) continue;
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
                    case LookDestination.ExileForPlay:
                        exiled = picked as Card;
                        moves.Add(new ZoneMove(picked, ZoneType.Exile) { ExpectedObject = originals[picked] });
                        break;
                }
            }

            if (Remainder == LookRemainder.ChosenBottom)
            {
                var order = await LibraryBottom.ChooseOrderAsync(resolution, player, remaining.Where(IsOriginal), looking)
                    .ConfigureAwait(false);
                resolution.Ct.ThrowIfCancellationRequested();
                if (!StillPlaying()) return;
                bottom.AddRange(order);
            }

            else if (Remainder == LookRemainder.Exile)
                moves.AddRange(remaining.Where(IsOriginal)
                    .Select(card => new ZoneMove(card, ZoneType.Exile) { ExpectedObject = originals[card] }));

            if (ZoneServiceRegistry.Get(player) is not { } zones)
            {
                ArrangeLibrary();
                ZoneService.MoveNonbattlefieldCards(moves);
            }
            else if (exiled is null)
                await zones.MoveCardsToAsync(moves, resolution, ArrangeLibrary).ConfigureAwait(false);
            else
            {
                // CR 400.7, 406.3, 614.6. Only the committed face-up exile of the allocated object grants play.
                var moved = await zones.MoveCardsReportingAsync(moves, resolution, ArrangeLibrary).ConfigureAwait(false);
                if (StillPlaying() && exiled is { Zone: ZoneType.Exile, IsExiledFaceDown: false }
                    && moved.Any(move => move.From == ZoneType.Library && move.To == ZoneType.Exile
                        && move.Original == originals[exiled] && move.Result == exiled.Ref))
                    ExilePlayPermission.GrantUntil(exiled, player, PermittedCastPrice.ItsManaCost,
                        ExilePlayExpiry.EndOfTurn, ResolvingGame.EventBus(resolution, null));
            }

            bool StillPlaying() => player.IsInGame && (decisions is null || decisions.IsSeated(player));
            bool IsOriginal(ICard card) => looking.Shows(card) && (card as Card)?.Ref == originals[card];

            void ArrangeLibrary()
            {
                if (!StillPlaying()) return;
                top.RemoveAll(card => !IsOriginal(card));
                bottom.RemoveAll(card => !IsOriginal(card));
                ScryAction.Arrange(player, top, bottom);
                if (Remainder == LookRemainder.RandomBottom)
                    LibraryBottom.PutInRandomOrder(player, remaining.Where(IsOriginal), looking);
            }

            ValueTask<ICard?> ChooseAsync(LookDestination destination, IReadOnlyList<ICard> offered, bool canFillExile)
            {
                var bottomPick = destination == LookDestination.Bottom;
                var playable = canFillExile && resolution.Game is { } game
                    ? offered.Where(card => CastJudge.CanPlayAfterLook(game, player, card, looking)).ToArray()
                    : [];
                var distribution = bottomPick || playable.Length != 0 ? new LibraryDistributionPick(bottomPick, playable) : null;
                return ChooseLookedAtLibraryCard(context, offered, offered, Question(destination), MayDecline, distribution);
            }
        }

        private static string Question(LookDestination destination) => destination switch
        {
            LookDestination.Hand => "Choose a card to put into your hand",
            LookDestination.Graveyard => "Choose a card to put into your graveyard",
            LookDestination.Top => "Choose a card to put on top of your library",
            LookDestination.Bottom => "Choose a card to put on the bottom of your library",
            LookDestination.ExileForPlay => "Choose a card to exile and play this turn",
            _ => throw new ArgumentOutOfRangeException(nameof(destination)),
        };
    }
}
