using Majik.Core.Cards;

namespace Majik.Core.Costs;

/// <summary>"Tap [N] untapped [noun] you control" as a cost (CR 602.2b).</summary>
public sealed class TapUntappedPermanentsCost : TapPermanentsCost, IRebindableCost
{
    private readonly PermanentNoun _noun;
    private readonly Permanent? _alreadyTapping;
    private readonly string? _printed;

    /// <param name="count">How many permanents are tapped.</param>
    /// <param name="noun">What each of them is.</param>
    /// <param name="alreadyTapping">The source when it does not count: the words say "another" or "other", or the same
    /// cost taps it with {T} (CR 601.2h: one permanent pays one tap).</param>
    /// <param name="printed">The words of the cost as the card prints them.</param>
    public TapUntappedPermanentsCost(int count, PermanentNoun noun, Permanent? alreadyTapping = null, string? printed = null)
    {
        Requirement = TapRequirement.Exactly(count);
        _noun = noun ?? throw new ArgumentNullException(nameof(noun));
        _alreadyTapping = alreadyTapping;
        _printed = printed;
    }

    public override TapRequirement Requirement { get; }

    public override string Description => _printed ?? $"tap {Requirement.Count} untapped {_noun.Text} you control";

    internal bool Matches(int count, string noun, Permanent? alreadyTapping) =>
        Requirement.Count == count && ReferenceEquals(_alreadyTapping, alreadyTapping)
        && PermanentNoun.Parse(noun)?.Text == _noun.Text;

    protected override bool Matches(Permanent permanent) =>
        !ReferenceEquals(permanent, _alreadyTapping) && _noun.Matches(permanent);

    public ICost RebindTo(object oldSource, object newSource) =>
        _alreadyTapping is not null && ReferenceEquals(oldSource, _alreadyTapping) && newSource is Permanent p
            ? new TapUntappedPermanentsCost(Requirement.Count, _noun, p, _printed)
            : this;
}
