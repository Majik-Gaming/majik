using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Costs;

/// <summary>"Tap [N] untapped [noun] you control" as a cost (CR 602.2b).</summary>
public sealed class TapUntappedPermanentsCost : TapPermanentsCost, IRebindableCost, IRecordsPaidObjects
{
    private ImmutableArray<PaidObject> _paid = [];
    private readonly PermanentNoun _noun;
    private readonly Permanent? _alreadyTapping;
    private readonly string? _printed;
    private readonly TapRequirement _requirement;

    /// <param name="count">How many permanents are tapped.</param>
    /// <param name="noun">What each of them is.</param>
    /// <param name="alreadyTapping">The source when it does not count: the words say "another" or "other", or the same
    /// cost taps it with {T} (CR 601.2h: one permanent pays one tap).</param>
    /// <param name="printed">The words of the cost as the card prints them.</param>
    public TapUntappedPermanentsCost(int count, PermanentNoun noun, Permanent? alreadyTapping = null, string? printed = null)
        : this(TapRequirement.Exactly(count), noun, alreadyTapping, printed)
    {
    }

    internal TapUntappedPermanentsCost(TapRequirement requirement, PermanentNoun noun, Permanent? alreadyTapping, string? printed)
    {
        _requirement = requirement;
        _noun = noun ?? throw new ArgumentNullException(nameof(noun));
        _alreadyTapping = alreadyTapping;
        ProjectedFilter = alreadyTapping is null ? _noun.ToFilter() : _noun.ToFilter() & ObjectFilter.Other;
        _printed = printed;
    }

    public override TapRequirement Requirement => _requirement;
    internal override ObjectFilter ProjectedFilter { get; }

    /// <summary>See <see cref="TapRequirement.PowerCountsFor"/>.</summary>
    internal Permanent? PowerCountsFor
    {
        // Only a station cost copies the requirement: every other tap cost is bound with null here.
        init => _requirement = value is null ? _requirement : _requirement with { PowerCountsFor = value };
    }

    internal bool Resolving
    {
        init => _requirement = value ? _requirement with { Resolving = true } : _requirement;
    }

    ObjectCostAction IRecordsPaidObjects.PaidAction => ObjectCostAction.Tap;

    ImmutableArray<PaidObject> IRecordsPaidObjects.PaidObjects => _paid;

    private protected override void Paying(IReadOnlyList<Permanent> tapped) =>
        _paid = [.. tapped.Select(p => new PaidObject(p.Ref, PaidObjectView.Of(p)))];

    public override string Description => _printed ?? $"tap {Requirement.Count} untapped {_noun.Text} you control";

    internal bool Matches(int count, string noun, Permanent? alreadyTapping) =>
        Requirement.Count == count && ReferenceEquals(_alreadyTapping, alreadyTapping)
        && PermanentNoun.Parse(noun)?.Text == _noun.Text;

    protected override bool Matches(Permanent permanent) =>
        !ReferenceEquals(permanent, _alreadyTapping) && _noun.Matches(permanent);

    public ICost RebindTo(object oldSource, object newSource) =>
        _alreadyTapping is not null && ReferenceEquals(oldSource, _alreadyTapping) && newSource is Permanent p
            ? new TapUntappedPermanentsCost(Requirement.PowerCountsFor is null ? Requirement : Requirement with { PowerCountsFor = p },
                _noun, p, _printed)
            : this;
}
