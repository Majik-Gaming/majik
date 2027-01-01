using System.Collections.Immutable;

namespace Majik.Core.Layers;

/// <summary>CR 601.2g, 605.3a. What a cost payment can see of an ability that an effect gives. The payment search asks
/// it of a grant that paying can change (<see cref="AbilityDef.PaymentSight"/>): a grant it can see nothing of changes
/// no payment, whatever its condition.</summary>
[Flags]
internal enum PaymentSight
{
    Nothing = 0,

    /// <summary>A keyword's name, which a filter can ask for ("creatures you control with flying have ...").</summary>
    Keyword = 1,

    /// <summary>CR 702.10c: its bearer may be tapped for mana at once.</summary>
    Haste = 2,

    /// <summary>An activated ability, a mana ability included (CR 602, 605.1a).</summary>
    Activated = 4,

    /// <summary>A trigger on becoming tapped: the payment reads its damage off the source it taps.</summary>
    TapTrigger = 8,

    /// <summary>It may be a triggered mana ability (CR 605.1b).</summary>
    ManaTrigger = 16,

    /// <summary>A static ability, which may change any characteristic of any object (CR 604, 613.6).</summary>
    Static = 32,

    /// <summary>What a kind that does not say may be: any ability but a static one.</summary>
    Unsaid = Activated | TapTrigger | ManaTrigger,
}

internal static class PaymentSights
{
    /// <summary>Everything a payment can see of <paramref name="abilities"/> together.</summary>
    internal static PaymentSight Of(ImmutableArray<AbilityDef> abilities)
    {
        var sight = PaymentSight.Nothing;
        foreach (var ability in abilities) sight |= ability.PaymentSight;
        return sight;
    }
}
