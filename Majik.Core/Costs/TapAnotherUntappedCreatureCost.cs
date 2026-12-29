using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.Costs;

/// <summary>
/// "Tap an untapped creature you control" other than the ability's source
/// (Springleaf Drum, Tyvar). A creature that just arrived may be tapped: this
/// is not the tap symbol (CR 302.6). The player chooses
/// (<see cref="ITapChoiceCost"/>); a mana ability's choice is not asked yet.
/// </summary>
public sealed class TapAnotherUntappedCreatureCost : TapPermanentsCost
{
    private readonly Permanent _self;

    public TapAnotherUntappedCreatureCost(Permanent self) =>
        _self = self ?? throw new ArgumentNullException(nameof(self));

    /// <summary>A choice made ahead of payment.</summary>
    public Permanent? Target
    {
        get => Chosen?.FirstOrDefault();
        set => ChooseTapped(value is null ? null : [value]);
    }

    public override TapRequirement Requirement { get; } = TapRequirement.Exactly(1);
    internal override ObjectFilter ProjectedFilter { get; } = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other;

    public override string Description => $"tap an untapped creature you control other than {_self.Name}";

    protected override bool Matches(Permanent permanent) =>
        !ReferenceEquals(permanent, _self) && permanent.IsEffectivelyCreature();
}
