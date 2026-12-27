using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>The one bot policy for "you may put a card, or up to that many cards, from your hand onto the battlefield" (and
/// for imprinting one), shared by both bot agents: take as many as allowed, the most valuable first
/// (<see cref="SacrificeTradePolicy.Value"/>), and none that would be wasted. It reads only the chooser's own hand and what
/// every player sees. A looked-at library card that would enter directly is judged the same way
/// (<see cref="Decisions.LibraryDistributionPick.ToBattlefield"/>).</summary>
public static class HandEntryPolicy
{
    /// <summary>Whether a pick of one card of a hand is for putting it in.</summary>
    public static bool Asks(BotIntent intent) => intent.HasAny(BotIntent.CheatIntoPlay);

    /// <summary>The one card to put in: the most valuable worth it, the first of equals. When none is: null, or the most
    /// valuable where one must be chosen (CR 609.3).</summary>
    public static ICard? Best(IEnumerable<ICard> candidates, bool optional = true)
    {
        var missing = ManaTypes.None;
        ICard? best = null;
        var bestScore = (Fixes: false, Value: int.MinValue);
        foreach (var card in candidates)
        {
            if (!Worth(card)) continue;
            if (best is null && card is { Zone: ZoneType.Hand, Owner: { } chooser }
                && CurrentCharacteristics.HasType(card, CardType.Land))
                missing = ManaTypes.Colors & ~ManaCouldProduce.Of(chooser, ReflectedLands.YouControl, colorsOnly: true);

            var score = (Fixes: AddsColor(card, missing), Value: SacrificeTradePolicy.Value(card));
            if (score.CompareTo(bestScore) <= 0) continue;
            (best, bestScore) = (card, score);
        }
        return best ?? (optional ? null : candidates.MaxBy(card => SacrificeTradePolicy.Value(card)));
    }

    private static bool AddsColor(ICard card, ManaTypes missing)
    {
        if (missing == ManaTypes.None || !CurrentCharacteristics.HasType(card, CardType.Land)) return false;
        foreach (var ability in card.Abilities)
            if (ability is IManaAbility mana && (ManaCouldProduce.TypesOf(mana.ManaGenerated) & missing) != 0) return true;
        return false;
    }

    private static IEnumerable<ICard> BestFirst(IEnumerable<ICard> candidates) =>
        candidates.Where(Worth).OrderByDescending(card => SacrificeTradePolicy.Value(card));

    /// <summary>Whether putting <paramref name="card"/> in, or imprinting it, buys anything. CR 107.3b: its X is 0, so a
    /// creature with no toughness of its own dies and a spell is copied for nothing. Nor one whose entry could only hit
    /// its owner's side (<see cref="EntryReturnPolicy"/>).</summary>
    internal static bool Worth(ICard card) =>
        !CastJudge.WastedAtZero(card)
        && !(ManaCost.Parse(card.ManaCost ?? "").HasX
            && (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)))
        && (card.Owner is not { Game: { } game } owner || EntryReturnPolicy.WorthEntry(card, owner, game.Players));

    /// <summary>Answer a pick of several of the chooser's own hand cards to put onto the battlefield
    /// (<see cref="BotIntent.CheatIntoPlay"/>). Returns false for any other request.</summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidates = request.Candidates ?? Array.Empty<object>();
        if (request.Kind != ChoiceKind.PickN || !Asks(request.Intent)
            || request.Chooser is not { } chooser || candidates.Count == 0
            || !candidates.All(c => c is ICard { Zone: ZoneType.Hand } card && card.Owner == chooser))
        {
            answer = Array.Empty<object>();
            return false;
        }

        answer = BestFirst(candidates.Cast<ICard>())
            .Take(request.Max)
            .Cast<object>().ToList();
        return true;
    }
}
