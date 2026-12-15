using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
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
public sealed record TotalCostPaymentKind(
    string Keyword,
    string Rule,
    string Action,
    string Objects,
    bool FromGraveyard,
    Func<ICard, Player, IReadOnlyList<ICard>> Candidates,
    Func<ICard, bool> IsFree,
    Func<ICard, IReadOnlyList<ICard>, IPaysPartOfTotal> Build);

/// <summary>
/// What a <see cref="TotalCostPayments"/> prompt carries beyond its list: the
/// answer a bot gives, and the judgement of every answer (CR 601.2h).
/// </summary>
/// <param name="Recommended">What a bot answers, in the order to give them up:
/// everything that costs it nothing, and beyond that only what its mana cannot
/// pay. Every one of them can pay for one mana of <paramref name="Rest"/>
/// together with the others.</param>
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

/// <summary>What is left of a total after the first objects of a
/// <see cref="TotalCostPayments.Plans"/> order pay their part, and the
/// permanents tapped to do so (they make no mana for this spell).</summary>
public sealed record TotalCostPaymentPlan(ManaCost Rest, IReadOnlyCollection<ICard> Tapped)
{
    public IReadOnlyCollection<ICard> Exiled { get; init; } = [];

    internal static TotalCostPaymentPlan From(ManaCost rest, IEnumerable<ICard> objects)
    {
        var selected = objects.ToArray();
        return new(rest, selected.Where(c => c.Zone == Zones.ZoneType.Battlefield).ToArray())
        {
            Exiled = selected.Where(c => c.Zone == Zones.ZoneType.Graveyard).ToArray(),
        };
    }

    internal Mana.ManaSpendContext ReserveIn(Mana.ManaSpendContext spend) => spend.Withholding(Tapped).Taking(Exiled);
}

/// <summary>
/// CR 601.2f-h — the one mechanism for delve (CR 702.66), improvise
/// (CR 702.126) and convoke (CR 702.51): once the total cost is locked in, the
/// player chooses which cards to exile or permanents to tap, each paying for
/// one mana of it, and the mana prompt asks for the rest. Every seat goes
/// through <see cref="ChooseAsync"/>: a person answers the prompt, a bot
/// answers it with <see cref="TotalCostPaymentPolicy"/>. The offer
/// (<see cref="Plans"/>) counts the same payments, so a spell is offered when
/// its cost can be paid with them.
/// </summary>
public static class TotalCostPayments
{
    /// <summary>The keywords, in the order they are asked.</summary>
    public static readonly IReadOnlyList<TotalCostPaymentKind> Kinds =
    [
        new("Delve", "CR 702.66a", "exile", "cards from your graveyard", FromGraveyard: true,
            (spell, caster) => GraveyardExileCostPolicy.LeastValuableFirst(
                caster.Zones.Graveyard.GetCards().Where(c => !ReferenceEquals(c, spell))),
            _ => true,
            (spell, chosen) => new DelveCost(spell, chosen)),
        new("Improvise", "CR 702.126a", "tap", "untapped artifacts you control", FromGraveyard: false,
            (_, caster) => CheapestToTapFirst(ImproviseAdditionalCost.AvailableArtifacts(caster)),
            TappingCostsNothing,
            (spell, chosen) => new ImproviseAdditionalCost(spell, chosen.OfType<Permanent>().ToList())),
        new("Convoke", "CR 702.51a", "tap", "untapped creatures you control", FromGraveyard: false,
            (_, caster) => CheapestToTapFirst(ConvokeAdditionalCost.AvailableCreatures(caster)),
            TappingCostsNothing,
            (spell, chosen) => new ConvokeAdditionalCost(spell, chosen.OfType<Permanent>().ToList())),
    ];

    /// <summary>The kinds <paramref name="spell"/> has, read from its keyword markers.</summary>
    public static IReadOnlyList<TotalCostPaymentKind> KindsOn(ICard spell)
    {
        ArgumentNullException.ThrowIfNull(spell);
        var keywords = spell.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).ToList();
        if (keywords.Count == 0) return [];
        return Kinds.Where(kind => keywords.Any(k => string.Equals(k, kind.Keyword, StringComparison.OrdinalIgnoreCase))).ToList();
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

    /// <summary>CR 702.51a / 702.126a — the permanents <paramref name="costs"/>
    /// tap to pay part of the total. A permanent tapped for the cost is not
    /// also tapped for mana (CR 601.2g-h).</summary>
    public static IReadOnlyCollection<ICard> TappedFor(IEnumerable<IAdditionalCost>? costs) =>
        costs is null ? [] : OnBattlefield(costs.OfType<IPaysPartOfTotal>().SelectMany(p => p.PaidWith));

    // A graveyard card of a permanent type is a Permanent object too: what is
    // tapped is what is on the battlefield.
    private static List<ICard> OnBattlefield(IEnumerable<ICard> paidWith) =>
        paidWith.Where(c => c is Permanent && c.Zone == Zones.ZoneType.Battlefield).ToList();

    /// <summary>The objects of <paramref name="chosen"/>, in order, that each
    /// pay for one mana of <paramref name="total"/>: one that would pay for
    /// nothing (no generic mana left, no mana of a convoking creature's
    /// colour) is left out, so it is not exiled or tapped.</summary>
    public static IReadOnlyList<ICard> Useful(TotalCostPaymentKind kind, ICard spell, IReadOnlyList<ICard> chosen, ManaCost total)
    {
        ArgumentNullException.ThrowIfNull(kind);
        var useful = new List<ICard>();
        foreach (var candidate in chosen)
        {
            // No more objects than the total has mana can each pay one.
            if (useful.Count >= total.TotalValue) break;
            useful.Add(candidate);
            if (kind.Build(spell, useful).ManaPaid(total) < useful.Count) useful.RemoveAt(useful.Count - 1);
        }
        return useful;
    }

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
    /// (CR 732.1).
    /// </summary>
    /// <param name="alternative">The alternative cost of the cast: one that
    /// exiles graveyard cards itself (escape) keeps that many back.</param>
    /// <param name="canPayRest">Whether the player's mana can pay a rest with
    /// the given permanents tapped; sizes the bot's answer. Null: not known.
    /// It counts every source the player could name, as the offer does, not
    /// only what auto-pay would take: a source that is sacrificed for mana
    /// (Lotus Bloom) is otherwise taken for mana the bot does not have, and
    /// the bot taps it for {1} instead.</param>
    public static Task<IReadOnlyList<IPaysPartOfTotal>> ChooseAsync(
        ICard spell,
        Player caster,
        IPlayerAgent agent,
        GameContext ctx,
        ManaCost total,
        IEnumerable<IAdditionalCost>? already,
        IAlternativeCost? alternative,
        Func<ManaCost, IReadOnlyCollection<ICard>, bool>? canPayRest,
        CancellationToken ct = default)
    {
        return ChooseAsync(spell, caster, agent, ctx, total, already, alternative,
            canPayRest is null ? null : plan => canPayRest(plan.Rest, plan.Tapped), ct);
    }

    internal static async Task<IReadOnlyList<IPaysPartOfTotal>> ChooseAsync(
        ICard spell, Player caster, IPlayerAgent agent, GameContext ctx, ManaCost total,
        IEnumerable<IAdditionalCost>? already, IAlternativeCost? alternative,
        Func<TotalCostPaymentPlan, bool>? canPayRest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(total);

        var result = new List<IPaysPartOfTotal>();
        var kinds = KindsOn(spell);
        if (kinds.Count == 0) return result;

        var carried = (already ?? []).OfType<IPaysPartOfTotal>().ToList();
        var rest = Remaining(total, carried);
        var used = new HashSet<ICard>(carried.SelectMany(p => p.PaidWith), ReferenceEqualityComparer.Instance);
        foreach (var kind in kinds)
        {
            // Chosen already (a caller that names the payment itself).
            var built = kind.Build(spell, []).GetType();
            if (carried.Any(p => p.GetType() == built)) continue;

            // CR 601.2h — every object that alone can pay for one mana of the
            // rest is offered, and as many may be chosen as can pay together
            // (the most is not the length of the list: five 1/1 white
            // creatures each pay a {W}, but a cost with one {W} takes one).
            var candidates = kind.Candidates(spell, caster).Where(c => !used.Contains(c)).ToList();
            var eligible = candidates.Where(c => kind.Build(spell, [c]).ManaPaid(rest) >= 1).ToList();
            // CR 702.138a — escape exiles other cards of the same graveyard:
            // the player keeps that many back, whichever they choose.
            var keptBack = kind.FromGraveyard && alternative is IChooseCardsCost exiles ? exiles.CardCount : 0;
            var most = Math.Min(kind.Build(spell, eligible).ManaPaid(rest), Math.Max(0, candidates.Count - keptBack));
            if (eligible.Count == 0 || most <= 0) continue;

            var offered = Offered(kind, spell, caster, rest, alternative, used);
            var free = offered.TakeWhile(kind.IsFree).Count();
            var recommended = offered.Take(Math.Max(Needed(kind, spell, offered, rest, used, canPayRest), free)).ToList();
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

            var picks = await Majik.Core.Decisions.AgentDecisions.Of(agent)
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

    /// <summary>
    /// The ways <paramref name="spell"/>'s kinds could pay part of
    /// <paramref name="total"/>: for 1, 2, ... objects in the order
    /// <see cref="ChooseAsync"/> offers them, what is left and what is tapped.
    /// The largest first. The offer asks whether the player's mana pays any
    /// rest; a bot's answer is sized by the same order
    /// (<see cref="TotalCostPaymentHint.Needed"/>), so a spell offered because
    /// of a plan is one the bot then pays that way.
    /// </summary>
    public static IEnumerable<TotalCostPaymentPlan> Plans(ICard spell, Player caster, ManaCost total, IAlternativeCost? alternative,
        IReadOnlyList<IPaysPartOfTotal>? already = null)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(total);
        var kinds = KindsOn(spell);
        if (kinds.Count == 0) yield break;

        // As in ChooseAsync, a preselected payment has already paid its
        // part. Kinds before the last pay all they can, the last one varies.
        var used = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        if (already is { Count: > 0 })
        {
            used.UnionWith(already.SelectMany(p => p.PaidWith));
            kinds = kinds.Where(kind => !already.Any(p => p.GetType() == kind.Build(spell, []).GetType())).ToList();
        }
        var rest = total;
        for (var i = 0; i < kinds.Count; i++)
        {
            var kind = kinds[i];
            var offered = Offered(kind, spell, caster, rest, alternative, used);
            if (i < kinds.Count - 1)
            {
                if (offered.Count == 0) continue;
                rest = kind.Build(spell, offered).PayPartOf(rest);
                foreach (var c in offered) used.Add(c);
                continue;
            }
            for (var count = offered.Count; count >= 1; count--)
            {
                var with = offered.Take(count).ToList();
                foreach (var left in kind.Build(spell, with).RestsAfter(rest))
                    yield return TotalCostPaymentPlan.From(left, used.Concat(with));
            }
            if (offered.Count == 0 && used.Count > 0)
                yield return TotalCostPaymentPlan.From(rest, used);
        }
    }

    // What the prompt offers: the kind's candidates that could each pay for
    // one mana of the rest, less what another cost of this cast uses.
    private static IReadOnlyList<ICard> Offered(
        TotalCostPaymentKind kind, ICard spell, Player caster, ManaCost rest, IAlternativeCost? alternative, HashSet<ICard> used)
    {
        var candidates = kind.Candidates(spell, caster).Where(c => !used.Contains(c)).ToList();
        var useful = Useful(kind, spell, candidates, rest);
        // CR 702.138a — escape exiles other cards of the same graveyard: they
        // are kept back (the last offered, the ones a bot values most).
        var keptBack = kind.FromGraveyard && alternative is IChooseCardsCost exiles ? exiles.CardCount : 0;
        var most = Math.Max(0, candidates.Count - keptBack);
        return useful.Count <= most ? useful : useful.Take(most).ToList();
    }

    // The fewest of the offered objects, in order, that leave a rest the
    // player's mana pays; all of them when none does (the cast then fails at
    // the mana payment and is reversed, CR 732.1).
    private static int Needed(
        TotalCostPaymentKind kind, ICard spell, IReadOnlyList<ICard> offered, ManaCost rest,
        HashSet<ICard> used, Func<TotalCostPaymentPlan, bool>? canPayRest)
    {
        if (canPayRest is null) return 0;
        for (var count = 0; count <= offered.Count; count++)
        {
            var with = offered.Take(count).ToList();
            IReadOnlyList<ManaCost> rests = count == 0 ? [rest] : kind.Build(spell, with).RestsAfter(rest);
            if (rests.Any(left => canPayRest(TotalCostPaymentPlan.From(left, used.Concat(with))))) return count;
        }
        return offered.Count;
    }

    // Tapping it costs a bot nothing: it has no ability to activate, and it is
    // not a creature that could attack this turn.
    private static bool TappingCostsNothing(ICard card) =>
        card is Permanent p && TapRank(p) == 0;

    private static IReadOnlyList<ICard> CheapestToTapFirst(IEnumerable<Permanent> permanents) =>
        permanents.Select((p, index) => (p, index))
            .OrderBy(t => TapRank(t.p)).ThenBy(t => t.index)
            .Select(t => (ICard)t.p).ToList();

    // 0: nothing lost by tapping it. 1: an attacker or an ability's source.
    // 2: a mana source (tapping it for mana pays as much or more).
    private static int TapRank(Permanent p)
    {
        if (p.Abilities.OfType<IManaAbility>().Any()) return 2;
        if (p.IsEffectivelyCreature() && !p.HasSummoningSickness) return 1;
        return p.Abilities.OfType<IActivatedAbility>().Any() ? 1 : 0;
    }

    private static string Braces(ManaCost cost) =>
        cost.ToBraceString() is { Length: > 0 } braced ? braced : "{0}";
}
