using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The shape of a card put from the hand that the rows of the spell, trigger and activated frames play.</summary>
internal static class HandEntryRows
{
    /// <summary>One card, tapped or not, with a printed bound or none. It records no ability and joins no combat: those are
    /// rows of their own events (<c>TriggeredRows</c>).</summary>
    internal static bool Plain(EffectDef.MayPutFromHand put) => put is
    {
        StampsEntry: false, EntersTappedAndAttacking: false, MaximumCount: null,
        MaximumManaValue: null or QuantityDef.Fixed { Value: > 0 },
    };
}
