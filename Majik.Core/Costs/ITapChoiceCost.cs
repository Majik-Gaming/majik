using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2h / 602.2b / 701.26a — a cost that taps untapped permanents the
/// player chooses: "Tap two untapped artifacts you control", "Tap another
/// untapped creature you control", crew (CR 702.122a) and saddle
/// (CR 702.171a). The choice is asked before anything is paid
/// (<see cref="TapChoice.ChooseForCostAsync"/>).
/// <para>None of these is the tap symbol, so a creature that has not been
/// under its controller's control since their most recent turn began may be
/// tapped for them (CR 302.6 limits only {T} and {Q}).</para>
/// </summary>
public interface ITapChoiceCost
{
    string Description { get; }

    /// <summary>What the tapped permanents must add up to.</summary>
    TapRequirement Requirement { get; }

    /// <summary>The permanents that could be tapped for this cost now.</summary>
    IReadOnlyList<Permanent> EligibleToTap(Player player);

    /// <summary>Record the player's choice; null forgets an earlier one.</summary>
    void ChooseTapped(IReadOnlyList<Permanent>? chosen);
}

/// <summary>A fixed count, any number, or a minimum total power.</summary>
public sealed record TapRequirement
{
    private TapRequirement(int count, int? totalPower)
    {
        Count = count;
        TotalPower = totalPower;
    }

    public static TapRequirement Exactly(int count) =>
        count > 0 ? new(count, null) : throw new ArgumentOutOfRangeException(nameof(count));

    public static TapRequirement PowerAtLeast(int power) =>
        power >= 0 ? new(0, power) : throw new ArgumentOutOfRangeException(nameof(power));

    public static TapRequirement AnyNumber => new(0, null);

    public int Count { get; }
    public int? TotalPower { get; }
    internal bool IsAnyNumber => Count == 0 && TotalPower is null;
    internal bool HasVariableCount => Count == 0;

    /// <summary>If this many taps can win immediately, the bot can spend every eligible permanent.</summary>
    internal int? WinningCount { get; init; }

    internal bool NoBenefit { get; init; }

    /// <summary>The permanent that gets counters equal to the tapped creature's power (station, CR 702.184a), so which
    /// creature is tapped matters to a bot; null for every other cost.</summary>
    internal Permanent? PowerCountsFor { get; init; }

    /// <summary>An optional tap during resolution uses the same combat judgment for consent and the picks.</summary>
    internal bool Resolving { get; init; }

    internal bool PreserveBlockers { get; init; }

    /// <summary>Why <paramref name="chosen"/> does not pay, or null when it does.</summary>
    public string? Refusal(IReadOnlyList<Permanent> chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        if (chosen.Distinct(ReferenceEqualityComparer.Instance).Count() != chosen.Count)
            return "The same permanent can't be tapped twice.";
        if (TotalPower is not { } needed)
            return IsAnyNumber || chosen.Count == Count ? null : $"Tap exactly {Count}.";
        var power = chosen.Sum(p => p.GetEffectivePower());
        return power >= needed ? null : $"The chosen creatures have total power {power}; {needed} or more is needed.";
    }

    /// <summary>
    /// The fewest permanents from <paramref name="eligible"/> that pay (their
    /// strongest first, for a power total), or null when they cannot.
    /// </summary>
    public IReadOnlyList<Permanent>? Fewest(IReadOnlyList<Permanent> eligible)
    {
        ArgumentNullException.ThrowIfNull(eligible);
        if (TotalPower is not { } needed)
            return eligible.Count >= Count ? eligible.Take(Count).ToList() : null;
        var picked = new List<Permanent>();
        var total = 0;
        foreach (var p in eligible.OrderByDescending(p => p.GetEffectivePower()))
        {
            if (total >= needed) break;
            picked.Add(p);
            total += p.GetEffectivePower();
        }
        return total >= needed ? picked : null;
    }
}

/// <summary>
/// The shared body of the activation costs that tap permanents the player
/// chooses. Pays with the recorded choice when it still pays; otherwise with
/// the fewest eligible permanents (a path that asks nobody: a bot's simulated
/// game).
/// </summary>
public abstract class TapPermanentsCost : ICost, ITapChoiceCost
{
    private IReadOnlyList<Permanent>? _chosen;

    public abstract string Description { get; }
    public abstract TapRequirement Requirement { get; }
    internal virtual Targeting.ObjectFilter? ProjectedFilter => null;

    /// <summary>Whether this untapped permanent of the payer's counts.</summary>
    protected abstract bool Matches(Permanent permanent);

    public IReadOnlyList<Permanent> EligibleToTap(Player player) =>
        player == null
            ? Array.Empty<Permanent>()
            : SacrificeChoice.Controlled(player)
                .Where(p => p.IsPresentOnBattlefield && !p.IsTapped && Matches(p))
                .ToList();

    public void ChooseTapped(IReadOnlyList<Permanent>? chosen) => _chosen = chosen?.ToList();

    /// <summary>The recorded choice, if any.</summary>
    protected IReadOnlyList<Permanent>? Chosen => _chosen;

    public bool CanPay(Player player) => player != null && (Requirement.IsAnyNumber || Requirement.Fewest(EligibleToTap(player)) is not null);

    private protected virtual OptionalPriceKind? PaidPrice => null;

    /// <summary>The permanents about to be tapped, for a cost that records them (CR 608.2h).</summary>
    private protected virtual void Paying(IReadOnlyList<Permanent> tapped)
    {
    }

    public void Pay(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var eligible = EligibleToTap(player);
        // CR 701.26a / 400.7 — a choice counts only while every permanent in it
        // is still eligible and it still pays; a stale one is ignored.
        var tapped = _chosen is { } c && c.All(eligible.Contains) && Requirement.Refusal(c) is null
            ? c
            : Requirement.Fewest(eligible)
              ?? throw new InvalidOperationException($"Cannot pay {Description}: not enough eligible permanents.");
        PayByTapping(player, tapped);
    }

    private protected void PayByTapping(Player player, IReadOnlyList<Permanent> tapped)
    {
        _chosen = null;
        Paying(tapped);
        using var change = Fx.ChangeTogether(player);
        foreach (var p in tapped) Fx.Tap(p, player, asCost: true, PaidPrice);
    }

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => true;
}

/// <summary>
/// CR 702.122a / 702.171a — "tap any number of other untapped creatures you
/// control with total power N or greater": the cost of crew and saddle. A
/// permanent that can't crew Vehicles pays no crew cost
/// (<paramref name="crews"/>); it still pays a saddle cost.
/// </summary>
public class TapCreaturesWithTotalPowerCost : TapPermanentsCost, IRebindableCost
{
    private readonly Permanent? _source;
    private readonly bool _crews;

    /// <param name="source">The Vehicle or Mount.</param>
    /// <param name="power">The total power needed.</param>
    /// <param name="crews">True for a crew cost.</param>
    public TapCreaturesWithTotalPowerCost(Permanent source, int power, bool crews = false) : this(power)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _crews = crews;
    }

    private protected TapCreaturesWithTotalPowerCost(int power, bool preserveBlockers = false) =>
        Requirement = TapRequirement.PowerAtLeast(power) with { PreserveBlockers = preserveBlockers };

    public override TapRequirement Requirement { get; }

    /// <summary>Whether this is the cost a definition means: that total power, that kind of keyword, on that source.</summary>
    internal bool Matches(int power, bool crews, Permanent? source) =>
        Requirement.TotalPower == power && _crews == crews && ReferenceEquals(_source, source);

    public override string Description =>
        $"tap any number of {(_source is null ? "" : "other ")}untapped creatures you control with total power {Requirement.TotalPower} or more";

    protected override bool Matches(Permanent permanent) =>
        !ReferenceEquals(permanent, _source) && permanent.IsEffectivelyCreature()
        && !(_crews && permanent.ActiveEffects?.CantCrew(permanent) == true);

    public ICost RebindTo(object oldSource, object newSource) =>
        ReferenceEquals(oldSource, _source) && newSource is Permanent p
            ? new TapCreaturesWithTotalPowerCost(p, Requirement.TotalPower!.Value, _crews)
            : this;
}
