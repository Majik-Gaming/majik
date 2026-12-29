using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.Costs;

/// <summary>
/// "Tap N untapped Elves you control" (Heritage Druid). The source itself may be one
/// of them; the player chooses (<see cref="ITapChoiceCost"/>).
/// </summary>
public sealed class TapElvesYouControlCost : TapPermanentsCost
{
    public TapElvesYouControlCost(int count = 3) => Requirement = TapRequirement.Exactly(count);

    public int Count => Requirement.Count;

    /// <summary>A choice made ahead of payment.</summary>
    public IReadOnlyList<Permanent>? Targets
    {
        get => Chosen?.ToList();
        set => ChooseTapped(value?.Take(Count).ToList<Permanent>());
    }

    public override TapRequirement Requirement { get; }
    internal override ObjectFilter ProjectedFilter { get; } = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSubtype.Elf);

    public override string Description => $"tap {Count} untapped Elves you control";

    protected override bool Matches(Permanent permanent) =>
        permanent.IsEffectivelyCreature() && CurrentCharacteristics.HasSubtype(permanent, CardSubtype.Elf);
}
