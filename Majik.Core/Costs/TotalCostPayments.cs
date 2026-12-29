using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Layers.Legacy;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2h, 702.51a, 702.66a, 702.126a — a payment that pays part of a
/// spell's total cost with something other than mana: each card exiled from
/// the graveyard (delve) or permanent tapped (convoke, improvise) pays for one
/// mana of the total. It is not an additional or alternative cost and does not
/// change the total (CR 702.51b, 702.66b, 702.126b): the total is locked in
/// first (CR 601.2f), then this pays its part and mana pays the rest.
/// <see cref="TotalCostPayments"/> is the one place that asks for it.
/// </summary>
public interface IPaysPartOfTotal : IAdditionalCost
{
    /// <summary>The cards exiled or permanents tapped, each paying for one mana.</summary>
    IReadOnlyList<ICard> PaidWith { get; }

    /// <summary>The mana left to pay once this pays its part of <paramref name="total"/>.</summary>
    ManaCost PayPartOf(ManaCost total);

    /// <summary>Every mana left there can be once this pays its part, where
    /// the payer chooses which mana each object pays for (convoke, CR
    /// 702.51a); <see cref="PayPartOf"/> is the first of them.</summary>
    IReadOnlyList<ManaCost> RestsAfter(ManaCost total) => [PayPartOf(total)];

    /// <summary>How many of <see cref="PaidWith"/> each pay one mana of
    /// <paramref name="total"/> (CR 601.2h). Without a choice of symbol
    /// (delve, improvise: CR 702.66a, 702.126a) it is the generic mana taken off.</summary>
    int ManaPaid(ManaCost total) => total.Generic - PayPartOf(total).Generic;
}

/// <summary>One keyword that pays part of a total cost (<see cref="IPaysPartOfTotal"/>).</summary>
/// <param name="Keyword">The keyword marker the card carries.</param>
/// <param name="Rule">The rule cited in the prompt.</param>
/// <param name="Action">What the player does with a chosen object ("exile", "tap").</param>
/// <param name="Objects">What is chosen, in the plural ("cards from your graveyard").</param>
/// <param name="FromGraveyard">The objects are graveyard cards, which another
/// cost of the same cast may also need (escape, CR 702.138a).</param>
/// <param name="Candidates">What <paramref name="Keyword"/> could pay with now,
/// in the order a bot gives them up: first what costs it nothing.</param>
/// <param name="IsFree">True when paying with the object costs a bot nothing.</param>
/// <param name="Build">The payment for the chosen objects.</param>
/// <param name="PaysItsColours">True when an object can pay for one mana of a
/// colour it has as well as for {1} (convoke, CR 702.51a); otherwise it pays
/// plain generic mana only (CR 702.66a, 702.126a).</param>
public sealed record TotalCostPaymentKind(
    string Keyword,
    string Rule,
    string Action,
    string Objects,
    bool FromGraveyard,
    Func<ICard, Player, IReadOnlyList<ICard>> Candidates,
    Func<ICard, bool> IsFree,
    Func<ICard, IReadOnlyList<ICard>, IPaysPartOfTotal> Build,
    bool PaysItsColours = false);

/// <summary>
/// What a <see cref="TotalCostPayments"/> prompt carries beyond its list: the
/// answer a bot gives, and the judgement of every answer (CR 601.2h).
/// </summary>
/// <param name="Recommended">What a bot answers, in the order to give them up:
/// everything that costs it nothing, and beyond that the fewest objects its
/// mana needs (<see cref="PartPaymentSearch"/>). Every one of them can pay for
/// one mana of <paramref name="Rest"/> together with the others.</param>
/// <param name="Kind">The keyword asked for.</param>
/// <param name="Spell">The spell being cast.</param>
/// <param name="Rest">The mana of the total this kind has to pay part of.</param>
public sealed record TotalCostPaymentHint(
    IReadOnlyList<ICard> Recommended, TotalCostPaymentKind Kind, ICard Spell, ManaCost Rest)
{
    /// <summary>
    /// Why <paramref name="picks"/> cannot be paid with, or null when each
    /// pays for one mana of <see cref="Rest"/> (CR 601.2h; for convoke, CR
    /// 702.51a: one creature can pay a colour it has, and another that has
    /// none of what is left of the cost pays for nothing). A pick that pays for
    /// nothing is refused and the prompt asked again, never left out of the
    /// payment unseen.
    /// </summary>
    public string? Refusal(IReadOnlyList<object> picks)
    {
        ArgumentNullException.ThrowIfNull(picks);
        var chosen = picks.OfType<ICard>().ToList();
        if (chosen.Count == 0) return null;
        var paid = Kind.Build(Spell, chosen).ManaPaid(Rest);
        return paid >= chosen.Count
            ? null
            : $"{Kind.Keyword} ({Kind.Rule}): only {paid} of the {chosen.Count} chosen can pay for one mana of "
                + $"{(Rest.ToBraceString() is { Length: > 0 } braced ? braced : "{0}")}; each chosen one must";
    }
}

/// <summary>
/// CR 601.2f-h — the one mechanism for delve (CR 702.66), improvise
/// (CR 702.126) and convoke (CR 702.51): once the total cost is locked in, the
/// player chooses which cards to exile or permanents to tap, each paying for
/// one mana of it, and the mana prompt asks for the rest. Every seat goes
/// through <see cref="ChooseAsync"/>: a person answers the prompt, a bot
/// answers it with <see cref="TotalCostPaymentPolicy"/>. The offer and the
/// bot's answer ask the one <see cref="PartPaymentSearch"/>, so a spell is
/// offered when its cost can be paid with them.
/// </summary>
public static class TotalCostPayments
{
    /// <summary>The keywords, in the order they are asked.</summary>
    public static readonly IReadOnlyList<TotalCostPaymentKind> Kinds =
    [
        new("Delve", "CR 702.66a", "exile", "cards from your graveyard", FromGraveyard: true,
            (spell, caster) => GraveyardExileCostPolicy.LeastValuableFirst(
                caster.Zones.Graveyard.GetCards().Where(c => c is not Permanent { IsToken: true } && !ReferenceEquals(c, spell)))
                .OrderBy(DelveResourceRank).ToArray(),
            card => DelveResourceRank(card) == 0,
            (spell, chosen) => new DelveCost(spell, chosen)),
        new("Improvise", "CR 702.126a", "tap", "untapped artifacts you control", FromGraveyard: false,
            (_, caster) => CheapestToTapFirst(ImproviseAdditionalCost.AvailableArtifacts(caster), preserveBlockers: true),
            card => card is Permanent permanent && TapRank(permanent, preserveBlockers: true) == 0,
            (spell, chosen) => new ImproviseAdditionalCost(spell, chosen.OfType<Permanent>().ToList())),
        new("Convoke", "CR 702.51a", "tap", "untapped creatures you control", FromGraveyard: false,
            (_, caster) => CheapestToTapFirst(ConvokeAdditionalCost.AvailableCreatures(caster)),
            TappingCostsNothing,
            (spell, chosen) => new ConvokeAdditionalCost(spell, chosen.OfType<Permanent>().ToList()),
            PaysItsColours: true),
    ];

    /// <summary>The kinds the card has, read from its keyword markers.</summary>
    public static IReadOnlyList<TotalCostPaymentKind> KindsOn(ICard spell) => KindsOn(spell, null);

    // A cast also reads abilities granted on the stack (CR 611.3a).
    internal static IReadOnlyList<TotalCostPaymentKind> KindsOn(ICard spell, Player? caster)
    {
        ArgumentNullException.ThrowIfNull(spell);
        if (caster is not null && LegacyBoard.CastCharacteristics(spell, caster) is { } characteristics)
            return Kinds.Where(kind => characteristics.HasKeyword(kind.Keyword)).ToList();
        var abilities = spell.Abilities;
        List<TotalCostPaymentKind>? found = null;
        for (var kindIndex = 0; kindIndex < Kinds.Count; kindIndex++)
        {
            var kind = Kinds[kindIndex];
            for (var i = 0; i < abilities.Count; i++)
            {
                if (abilities[i] is not KeywordAbility marker
                    || !marker.Keyword.Equals(kind.Keyword, StringComparison.OrdinalIgnoreCase)) continue;
                (found ??= []).Add(kind);
                break;
            }
        }
        return found is not null ? found : Array.Empty<TotalCostPaymentKind>();
    }

    internal static bool HasConvoke(ICard spell, Player caster) => HasKind(spell, caster, "Convoke");

    internal static bool HasKind(ICard spell, Player caster, string keyword)
    {
        if (LegacyBoard.CastCharacteristics(spell, caster) is { } characteristics)
            return characteristics.HasKeyword(keyword);
        foreach (var ability in spell.Abilities)
            if (ability is KeywordAbility marker && marker.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>CR 601.2g-h, 702.51a. The only permanent that gives <paramref name="spell"/> one of
    /// <paramref name="used"/>. A mana ability that sacrifices it ends the keyword before the cost is
    /// paid, so mana made that way cannot pay beside it. Null when the spell has every kind itself or
    /// more than one permanent grants it.</summary>
    internal static Permanent? GranterNeededBy(ICard spell, Player caster, IEnumerable<TotalCostPaymentKind> used)
    {
        var own = KindsOn(spell);
        return used.All(own.Contains) ? null : LegacyBoard.OnlyStackGranter(caster);
    }

    /// <inheritdoc cref="GranterNeededBy(ICard, Player, IEnumerable{TotalCostPaymentKind})"/>
    internal static Permanent? GranterNeededBy(ICard spell, Player caster, IEnumerable<IAdditionalCost>? costs)
    {
        var parts = costs?.OfType<IPaysPartOfTotal>().Select(part => part.GetType()).ToList();
        return parts is not { Count: > 0 } ? null
            : GranterNeededBy(spell, caster, Kinds.Where(kind => parts.Contains(kind.Build(spell, []).GetType())));
    }

    /// <summary>The mana left of <paramref name="total"/> once every
    /// <see cref="IPaysPartOfTotal"/> among <paramref name="costs"/> has paid its part.</summary>
    public static ManaCost Remaining(ManaCost total, IEnumerable<IAdditionalCost>? costs)
    {
        ArgumentNullException.ThrowIfNull(total);
        if (costs is null) return total;
        foreach (var part in costs.OfType<IPaysPartOfTotal>()) total = part.PayPartOf(total);
        return total;
    }

    /// <summary>Every mana that can be left of <paramref name="total"/> once
    /// <paramref name="costs"/> have paid their part, the one
    /// <see cref="Remaining"/> gives first. The payer chooses which by what
    /// their mana pays.</summary>
    public static IReadOnlyList<ManaCost> Rests(ManaCost total, IEnumerable<IAdditionalCost>? costs)
    {
        ArgumentNullException.ThrowIfNull(total);
        IReadOnlyList<ManaCost> rests = [total];
        if (costs is null) return rests;
        foreach (var part in costs.OfType<IPaysPartOfTotal>())
        {
            rests = rests.Count == 1
                ? part.RestsAfter(rests[0])
                : rests.SelectMany(part.RestsAfter).DistinctBy(rest => rest.ToBraceString()).ToList();
        }
        return rests;
    }

    /// <summary>CR 702.51a / 702.126a / 702.180b — the permanents <paramref name="costs"/>
    /// tap to pay part of the total or, for harmonize, to reduce it. A permanent tapped for the cost is not
    /// also tapped for mana (CR 601.2g-h).</summary>
    public static IReadOnlyCollection<ICard> TappedFor(IEnumerable<IAdditionalCost>? costs) =>
        costs is null ? [] : OnBattlefield(costs.SelectMany(cost => cost switch
        {
            IPaysPartOfTotal part => part.PaidWith,
            HarmonizeTapCost { Creature: { } creature } => [creature],
            _ => [],
        }));

    // A graveyard card of a permanent type is a Permanent object too: what is
    // tapped is what is on the battlefield.
    private static List<ICard> OnBattlefield(IEnumerable<ICard> paidWith) =>
        paidWith.Where(c => c is Permanent && c.IsPresentOnBattlefield).ToList();

    /// <summary>
    /// CR 601.2h — ask <paramref name="caster"/> what pays part of
    /// <paramref name="total"/>, the locked-in total cost (CR 601.2f), for each
    /// kind <paramref name="spell"/> has and <paramref name="already"/> does not
    /// carry. Asked before the mana prompt, which then asks for
    /// <see cref="Remaining"/>. Nothing is exiled or tapped here: the returned
    /// costs are paid with the spell's other costs. Choosing nothing is
    /// allowed. Nothing is asked when nothing could be paid this way (an empty
    /// graveyard, no generic mana in the total). A cancel or an answer naming
    /// something that was not offered throws <see cref="CastCancelledException"/>
    /// (CR 734.1).
    /// </summary>
    /// <param name="alternative">The alternative cost of the cast: one that
    /// exiles graveyard cards itself (escape) keeps that many back.</param>
    /// <param name="payment">What the caster pays with: a bot's answer is the
    /// objects <see cref="PartPaymentSearch"/> names for it, first with the mana
    /// that takes no other object (<see cref="BotManaPolicy.TakesNoOtherObject"/>),
    /// then with a tap of another permanent and a source made to be spent
    /// as well (<see cref="BotManaPolicy.MayTapOrSpend"/>).</param>
    internal static async Task<IReadOnlyList<IPaysPartOfTotal>> ChooseAsync(
        ICard spell, Player caster, GameContext ctx, TotalCost total,
        IEnumerable<IAdditionalCost>? already, IAlternativeCost? alternative,
        PaymentContext payment, CancellationToken ct, IReadOnlySet<ObjectRef>? graveyardBeforeMana = null)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(total);

        var result = new List<IPaysPartOfTotal>();
        var kinds = KindsOn(spell, caster);
        if (kinds.Count == 0) return result;

        var carried = (already ?? []).OfType<IPaysPartOfTotal>().ToList();
        var rest = graveyardBeforeMana is null ? Remaining(total.Mana, carried) : total.ManaToPay;
        var used = new HashSet<ICard>(carried.SelectMany(p => p.PaidWith), ReferenceEqualityComparer.Instance);
        // A kind chosen already is a caller that names the payment itself.
        var toAsk = kinds.Where(kind =>
        {
            if (graveyardBeforeMana is not null) return kind.FromGraveyard;
            var built = kind.Build(spell, []).GetType();
            return !carried.Any(p => p.GetType() == built);
        }).ToList();
        for (var at = 0; at < toAsk.Count; at++)
        {
            var kind = toAsk[at];

            // CR 601.2h — every object that alone can pay for one mana of the
            // rest is offered, and as many may be chosen as can pay together
            // (the most is not the length of the list: five 1/1 white
            // creatures each pay a {W}, but a cost with one {W} takes one).
            var candidates = Available(kind, spell, caster, used, total.Spend);
            var eligible = rest.PlainGeneric > 0 ? candidates
                : candidates.Where(c => kind.Build(spell, [c]).ManaPaid(rest) >= 1).ToList();
            var available = Math.Max(0, candidates.Count - KeptBack(kind, alternative));
            if (graveyardBeforeMana is not null)
                eligible = eligible.OfType<Card>().Where(c => !graveyardBeforeMana.Contains(c.Ref)).Cast<ICard>().ToList();
            var most = Math.Min(kind.Build(spell, eligible).ManaPaid(rest), available);
            if (eligible.Count == 0 || most <= 0) continue;

            var recommended = graveyardBeforeMana is null
                ? Recommend(spell, caster, total, alternative, payment, toAsk.Skip(at).ToList(),
                    rest, used, result.SelectMany(p => p.PaidWith).ToList(), candidates)
                : eligible.Where(kind.IsFree).Take(most).ToList();
            var request = new ChoiceRequest(
                ChoiceKind.PickN,
                $"{kind.Keyword}: choose up to {most} {kind.Objects} to {kind.Action}. "
                    + $"Each pays for one mana of {Braces(rest)} ({kind.Rule}).",
                Min: 0,
                Max: most,
                Candidates: eligible.Cast<object>().ToList(),
                Intent: BotIntent.TotalCostPayment,
                Optional: true)
            {
                Chooser = caster,
                Cancellable = true,
                PaysPartOfTotal = new TotalCostPaymentHint(recommended, kind, spell, rest),
            };

            var picks = await payment.Decisions!
                .Ask(Majik.Core.Decisions.DeclarativeChoice.Of(caster, ctx, request), ct).ConfigureAwait(false);

            // In the offered order, so the same answer always pays the same way.
            // Each one pays for one mana: an answer where one does not is refused
            // by the prompt's judgement (TotalCostPaymentHint.Refusal), not trimmed.
            var chosen = eligible.Where(o => picks.Contains(o, ReferenceEqualityComparer.Instance)).ToList();
            if (chosen.Count == 0) continue;
            var cost = kind.Build(spell, chosen);
            result.Add(cost);
            rest = cost.PayPartOf(rest);
            foreach (var c in chosen) used.Add(c);
        }
        return result;
    }

    // CR 702.138a — escape exiles other cards of the same graveyard: the player
    // keeps that many back, whichever they choose.
    private static int KeptBack(TotalCostPaymentKind kind, IAlternativeCost? alternative) =>
        kind.FromGraveyard && alternative?.PermissionCost is IChooseCardsCost exiles ? exiles.CardCount : 0;

    // CR 601.2h — a fixed tap or exile already named by another cost cannot
    // be paid again. A creature to be sacrificed can still tap first.
    private static List<ICard> Available(TotalCostPaymentKind kind, ICard spell, Player caster,
        HashSet<ICard> used, ManaSpendContext spend)
    {
        var reserved = kind.FromGraveyard ? spend.Taken : spend.Tapped;
        return kind.Candidates(spell, caster).Where(c => !used.Contains(c)
            && reserved?.Contains(c, ReferenceEqualityComparer.Instance) != true).ToList();
    }

    /// <summary>
    /// What a bot pays with at the prompt for the first of <paramref name="kinds"/>:
    /// the objects <see cref="PartPaymentSearch"/> names for all the kinds still
    /// to be asked, those that pay as the first. First with the mana that takes
    /// no other object; if that finds nothing, with the mana that taps another
    /// permanent or is made to be spent as well. Neither: nothing (the bot's
    /// mana cannot pay what is left, and the cast is reversed, CR 734.1).
    /// </summary>
    private static IReadOnlyList<ICard> Recommend(
        ICard spell, Player caster, TotalCost total, IAlternativeCost? alternative, PaymentContext payment,
        IReadOnlyList<TotalCostPaymentKind> kinds, ManaCost rest, IReadOnlyCollection<ICard> used,
        IReadOnlyCollection<ICard> chosenHere, IReadOnlyList<ICard> candidates)
    {
        // What was chosen at the prompts before this one is set aside.
        var spend = total.Spend
            .Withholding(chosenHere.Where(c => c.IsPresentOnBattlefield).ToArray())
            .Taking(chosenHere.Where(c => c.Zone == Zones.ZoneType.Graveyard).ToArray());
        foreach (var counted in new Func<IManaAbility, bool>[] { BotManaPolicy.TakesNoOtherObject, BotManaPolicy.MayTapOrSpend })
        {
            var search = SearchFor(spell, caster, rest, total, spend, used, kinds, alternative,
                new ManaAvailability(payment, counted), candidates);
            if (search.RecommendByKind() is not { } set) continue;
            return set.Where(t => t.Kind == 0).Select(t => t.Card).ToList();
        }
        return [];
    }

    /// <summary>
    /// The search for what pays part of <paramref name="rest"/> with
    /// <paramref name="kinds"/>, none of <paramref name="used"/>: the one
    /// question of the offer (<see cref="PartPaymentSearch.Exists"/>) and of a
    /// bot's answer. <paramref name="spend"/> already sets aside what other
    /// costs of the cast use.
    /// </summary>
    internal static PartPaymentSearch SearchFor(
        ICard spell, Player caster, ManaCost rest, TotalCost total, ManaSpendContext spend,
        IEnumerable<ICard> used, IReadOnlyList<TotalCostPaymentKind> kinds, IAlternativeCost? alternative,
        ManaAvailability mana, IReadOnlyList<ICard>? firstCandidates = null)
    {
        var taken = new HashSet<ICard>(used, ReferenceEqualityComparer.Instance);
        var parts = kinds.Select((kind, index) =>
        {
            var candidates = index == 0 && firstCandidates is not null ? firstCandidates
                : Available(kind, spell, caster, taken, spend);
            var keptBack = KeptBack(kind, alternative);
            return new PartPaymentSearch.Kind(kind, candidates, keptBack > 0 ? Math.Max(0, candidates.Count - keptBack) : null);
        }).ToList();
        return new PartPaymentSearch(caster, rest, spend, mana,
            (left, under) => mana.CanPayWithAnySource(total.SpendAsAnyColor ? left.WithColoredFoldedToGeneric() : left, under, spell),
            parts);
    }

    // Preserve cards the caster can still use from the graveyard first,
    // then creatures they can bring back (CR 702.34, 702.138, 702.180).
    internal static int DelveResourceRank(ICard card) =>
        card is Card { PrintedEscape: not null } or Card { RuntimeEscapeCost: not null }
            or Card { PrintedFlashback: not null } or Card { RuntimeFlashbackCost: not null } or Card { PrintedHarmonize: not null }
            ? 2
            : CurrentCharacteristics.HasType(card, Cards.Types.CardType.Creature) ? 1 : 0;

    // A creature that cannot attack can convoke beside the mana reserved
    // for the next spell. Improvise also accounts for its value as a blocker.
    private static bool TappingCostsNothing(ICard card) =>
        card is Permanent p && TapRank(p) == 0;

    private static IReadOnlyList<ICard> CheapestToTapFirst(IEnumerable<Permanent> permanents, bool preserveBlockers = false) =>
        permanents.Select((p, index) => (p, index))
            .OrderBy(t => TapRank(t.p, preserveBlockers)).ThenBy(t => t.index)
            .Select(t => (ICard)t.p).ToList();

    // 0: nothing lost by tapping it. 1: an attacker, blocker or ability's source.
    // 2: a mana source (tapping it for mana pays as much or more).
    internal static int TapRank(Permanent p, bool preserveBlockers = false)
    {
        if (p.Abilities.OfType<IManaAbility>().Any()) return 2;
        if (p.IsEffectivelyCreature() && (preserveBlockers || !p.HasSummoningSickness)) return 1;
        return p.Abilities.OfType<IActivatedAbility>().Any() ? 1 : 0;
    }

    private static string Braces(ManaCost cost) =>
        cost.ToBraceString() is { Length: > 0 } braced ? braced : "{0}";
}
