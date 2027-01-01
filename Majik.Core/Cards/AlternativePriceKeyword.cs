namespace Majik.Core.Cards;

/// <summary>The keyword form of a printed alternative cost.</summary>
public enum AlternativePriceKeyword
{
    /// <summary>CR 702.137a — the mana price allowed after an opponent loses life.</summary>
    Spectacle,
    /// <summary>CR 702.74a — the price linked to the sacrifice-on-entry trigger.</summary>
    Evoke,
    /// <summary>CR 702.117a — the price allowed after a friendly player casts another spell.</summary>
    Surge,
    /// <summary>CR 702.190a–b — a price that returns an unblocked attacker during declare blockers.</summary>
    Sneak,
    /// <summary>CR 702.173a — a price opened by combat damage dealt by the caster's Assassin or commander.</summary>
    Freerunning,
    /// <summary>CR 702.76a — a price opened by the caster's combat damage source sharing a creature type.</summary>
    Prowl,
    /// <summary>CR 702.109a — the price that gives haste and returns the permanent to hand at the next end step.</summary>
    Dash,
    /// <summary>CR 702.152a — the price that gives haste and a draw on death, and sacrifices at the next end step.</summary>
    Blitz,
    /// <summary>CR 702.185a — the price from hand that exiles at the next end step, to be cast on a later turn.</summary>
    Warp,
}
