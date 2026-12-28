using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>CR 400.7, 401.4, 608.2g, 614.6. Offers spells from the actual results of a library exile.
/// The caller supplies the price and spell constraints, cast limit, and any library that receives the rest.</summary>
internal static class ExiledCastBatch
{
    internal static async ValueTask ResolveAsync(ResolutionContext resolution, ZoneService zones,
        Player caster, IReadOnlyList<ZoneMove> moves, EffectCast price, DecisionContext choice,
        int maximumCasts, Player? bottomFor = null)
    {
        var committed = await zones.MoveCardsReportingAsync(moves, resolution).ConfigureAwait(false);
        var exiled = committed.Where(move => move is { From: ZoneType.Library, To: ZoneType.Exile, Result: not null })
            .ToDictionary(move => move.Original.CardId, move => move.Result!.Value);

        if (resolution.Game is { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot })
        {
            var attempted = new HashSet<ObjectRef>();
            int castCount = 0;
            // Each announcement can change which spells and targets are legal for the next cast.
            while (castCount < maximumCasts && !caster.HasLost && bottomFor is not { IsInGame: false }
                && Available() is { Length: > 0 } options)
            {
                var question = new ChooseOne<ICard>(caster, choice, options, Optional: true)
                {
                    RebuildAfterDeparture = original => !caster.HasLost && bottomFor is not { IsInGame: false }
                        && Available() is { Length: > 0 } live
                        ? (ChooseOne<ICard>)original with { Options = live } : null,
                };
                var selected = await resolution.Decisions.Ask(question, resolution.Ct).ConfigureAwait(false);
                if (selected is not Card chosen || caster.HasLost || bottomFor is { IsInGame: false }) break;
                if (exiled.TryGetValue(chosen.InstanceId, out var reference) && attempted.Add(reference)
                    && IsFaceUpExile(chosen, reference)
                    && await cast(caster, chosen, price.ForExiledObject(reference), resolution.Ct).ConfigureAwait(false))
                    castCount++;
                // A declined way or an incomplete cast leaves the card for the remainder instruction.
                if (maximumCasts == 1) break;
            }

            ICard[] Available() => moves.Select(move => (Card)move.Card)
                .Where(card => exiled.TryGetValue(card.InstanceId, out var reference) && !attempted.Contains(reference)
                    && IsFaceUpExile(card, reference) && whyNot(caster, card, price.ForExiledObject(reference)) is null)
                .ToArray();
        }

        if (bottomFor is not { IsInGame: true }) return;
        var rest = new List<ZoneMove>();
        foreach (var move in moves)
            if (move.Card is Card card && exiled.TryGetValue(card.InstanceId, out var reference) && StillExiled(card, reference))
                rest.Add(new ZoneMove(card, ZoneType.Library) { ExpectedObject = reference });
        if (rest.Count > 0) await zones.MoveToRandomLibraryBottomAsync(rest, bottomFor, resolution).ConfigureAwait(false);
    }

    private static bool IsFaceUpExile(Card card, ObjectRef reference) =>
        !card.IsExiledFaceDown && StillExiled(card, reference);

    private static bool StillExiled(Card card, ObjectRef reference) =>
        !card.HasLeftTheGame && card.Zone == ZoneType.Exile && card.Ref == reference;
}
