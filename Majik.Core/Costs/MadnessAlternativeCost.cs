using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.35a. The alternative mana price named by a resolving madness ability.
/// </summary>
public sealed class MadnessAlternativeCost : IAlternativeCost
{
    public string Description => $"Madness {AlternativeManaCost.ToBraceString()}";
    public ManaCost AlternativeManaCost { get; }

    public MadnessAlternativeCost(ManaCost madnessCost)
    {
        AlternativeManaCost = madnessCost ?? throw new ArgumentNullException(nameof(madnessCost));
    }

    public bool CanCastFor(ICard card, Player caster) =>
        card.Zone == ZoneType.Exile && ReferenceEquals(card.Owner, caster);

    public void OnResolved(ICard card, Player caster)
    {
        // Card was in exile during the cast; default resolution destination
        // (graveyard for instant/sorcery, battlefield for permanent) is
        // already handled by StackResolver. Nothing extra needed —
        // OnResolved is a no-op for Madness post-resolution.
    }
}
