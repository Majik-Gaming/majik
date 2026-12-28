using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.Zones;

public enum RevealMatch { Land, Nonland, ChosenKind }
public enum RevealHitDestination { Keep, Hand, Battlefield, BattlefieldTapped }
public enum RevealRemainderDestination { RandomBottom, ChosenBottom, Graveyard, Hand }

/// <summary>CR 701.20, 401.4, 609.3. One public reveal in order through the first match. The
/// matched object and its actual move are separate: a replacement can divert or prevent that move.</summary>
internal static class LibraryRevealUntil
{
    /// <summary>The choices of "choose land or nonland", in the printed order.</summary>
    internal static readonly IReadOnlyList<string> Kinds = Array.AsReadOnly(new[] { "Land", "Nonland" });
    internal static readonly IReadOnlyList<string> DrawOrReveal = Array.AsReadOnly(new[]
    {
        "Draw a card", "Reveal until a land", "Reveal until a nonland",
    });
    private static readonly IReadOnlyList<BotIntent> KindIntents = Array.AsReadOnly(new[] { BotIntent.Tutor, BotIntent.Tutor });
    private static readonly IReadOnlyList<BotIntent> PreferReveal = Array.AsReadOnly(new[]
    {
        BotIntent.Draw, BotIntent.CardAdvantage, BotIntent.CardAdvantage,
    });
    private static readonly IReadOnlyList<BotIntent> PreferDraw = Array.AsReadOnly(new[]
    {
        BotIntent.Draw, BotIntent.BenefitsOpponent, BotIntent.BenefitsOpponent,
    });

    internal readonly record struct Result(ICard? Found, ObjectRef? Original, CommittedZoneMove? Move);

    internal static async ValueTask<RevealMatch> ChooseKindAsync(Player player, ResolutionContext ctx)
    {
        if (ctx.DecisionsOf(player) is not { } decisions || !decisions.IsSeated(player)) return RevealMatch.Land;
        var choice = await decisions.ModeAsync(player, ctx.Game, Kinds, KindIntents, ctx.Ct).ConfigureAwait(false);
        return choice == 0 ? RevealMatch.Land : RevealMatch.Nonland;
    }

    internal static async ValueTask<RevealMatch?> ChooseInsteadOfDrawAsync(Player drawer, IDecisions decisions,
        DecisionContext offer, Func<bool> stillApplies, CancellationToken ct)
    {
        var choice = new ChooseOption(drawer, offer with { Reason = DecisionReason.Modes }, DrawOrReveal)
        {
            Intents = offer.Intent == BotIntent.CardAdvantage ? PreferReveal : PreferDraw,
            RebuildAfterDeparture = original => stillApplies() ? original : null,
        };
        var selected = await decisions.Ask(choice, ct).ConfigureAwait(false);
        return selected switch
        {
            [1] => RevealMatch.Land,
            [2] => RevealMatch.Nonland,
            _ => null,
        };
    }

    internal static ValueTask<Result> ResolveAsync(Player player, ResolutionContext ctx, string reason,
        RevealMatch match, RevealHitDestination hit, RevealRemainderDestination remainder) =>
        ResolveAsync(player, ctx, reason, match switch
        {
            RevealMatch.Land => static card => CurrentCharacteristics.HasType(card, CardType.Land),
            RevealMatch.Nonland => static card => !CurrentCharacteristics.HasType(card, CardType.Land),
            _ => throw new ArgumentOutOfRangeException(nameof(match)),
        }, hit, remainder);

    internal static async ValueTask<Result> ResolveAsync(Player player, ResolutionContext ctx, string reason,
        Func<ICard, bool> match, RevealHitDestination hit, RevealRemainderDestination remainder)
    {
        ctx.Ct.ThrowIfCancellationRequested();
        if (!StillPlaying() || player.Zones.Library.Count == 0) return default;

        var (revealed, hits) = RevealAndChoose.FindUntil(player, match, count: 1);
        var found = hits.Count == 0 ? null : hits[0];
        var original = (found as Card)?.Ref;
        using var shown = RevealAndChoose.ShowLibraryCards(player, revealed, reason, reveals: true);
        CommittedZoneMove? moved = null;
        if (!StillPlaying()) return new(found, original, moved);

        // CR 608.2c. When the whole prefix goes to hand, it is one placement. A refused or
        // diverted hit in the other forms is still the hit, and the rest never includes it.
        if (hit == RevealHitDestination.Hand && remainder == RevealRemainderDestination.Hand)
        {
            moved = await MoveAsync(revealed.Where(Available).Select(card => Move(card, ZoneType.Hand)).ToArray())
                .ConfigureAwait(false);
            return new(found, original, moved);
        }

        if (found is not null)
        {
            revealed.RemoveAt(revealed.Count - 1);
            if (hit != RevealHitDestination.Keep && Available(found))
            {
                var to = hit == RevealHitDestination.Hand ? ZoneType.Hand : ZoneType.Battlefield;
                moved = await MoveAsync([Move(found, to)]).ConfigureAwait(false);
            }
        }

        if (!StillPlaying()) return new(found, original, moved);
        switch (remainder)
        {
            case RevealRemainderDestination.RandomBottom:
                LibraryBottom.PutInRandomOrder(player, revealed, shown);
                break;
            case RevealRemainderDestination.ChosenBottom:
                await LibraryBottom.PutInChosenOrderAsync(ctx, player, revealed, shown).ConfigureAwait(false);
                break;
            case RevealRemainderDestination.Graveyard:
            case RevealRemainderDestination.Hand:
                var to = remainder == RevealRemainderDestination.Graveyard ? ZoneType.Graveyard : ZoneType.Hand;
                var rest = revealed.Where(Available).Select(card => Move(card, to)).ToArray();
                if (rest.Length != 0)
                    await Zones().MoveCardsToAsync(rest, ctx).ConfigureAwait(false);
                break;
        }

        return new(found, original, moved);

        bool Available(ICard card) => shown.Shows(card) && !ZoneService.BlocksUnownedZoneWrite(card)
            && (card is Card concrete ? ReferenceEquals(concrete.HeldBy, player.Zones.Library)
                : player.Zones.Library.ContainsCard(card));

        bool StillPlaying() => player.IsInGame && (ctx.DecisionsOf(player) is not { } decisions || decisions.IsSeated(player));

        ZoneService Zones() => ResolvingGame.Zones(ctx, null) ?? ZoneServiceRegistry.Get(player)
            ?? Game.GameBuilder.BuildDetached().Services.Zones;

        ZoneMove Move(ICard card, ZoneType to) => new(card, to, player,
            EntersTapped: to == ZoneType.Battlefield && hit == RevealHitDestination.BattlefieldTapped)
        {
            ExpectedObject = (card as Card)?.Ref,
        };

        async ValueTask<CommittedZoneMove?> MoveAsync(IReadOnlyList<ZoneMove> moves)
        {
            if (moves.Count == 0) return null;
            var results = await Zones().MoveCardsReportingAsync(moves, ctx).ConfigureAwait(false);
            foreach (var move in results)
                if (move.Original == original) return move;
            return null;
        }
    }
}
