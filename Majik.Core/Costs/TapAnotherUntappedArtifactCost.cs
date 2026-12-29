using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.Costs;

/// <summary>
/// "Tap an untapped artifact you control" (Urza, Lord High Artificer). The
/// source may be the one tapped when it is an artifact, and an artifact
/// creature that just arrived may be tapped: this is not the tap symbol
/// (CR 302.6). The player chooses (<see cref="ITapChoiceCost"/>); a mana
/// ability's choice is not asked yet.
/// </summary>
public sealed class TapAnotherUntappedArtifactCost : TapPermanentsCost
{
    public TapAnotherUntappedArtifactCost(Permanent? self = null) { _ = self; }

    /// <summary>A choice made ahead of payment.</summary>
    public Permanent? Target
    {
        get => Chosen?.FirstOrDefault();
        set => ChooseTapped(value is null ? null : [value]);
    }

    public override TapRequirement Requirement { get; } = TapRequirement.Exactly(1);
    internal override ObjectFilter ProjectedFilter { get; } = ObjectFilter.Is(CardType.Artifact);

    public override string Description => "tap an untapped artifact you control";

    protected override bool Matches(Permanent permanent) => CurrentCharacteristics.HasType(permanent, CardType.Artifact);
}
