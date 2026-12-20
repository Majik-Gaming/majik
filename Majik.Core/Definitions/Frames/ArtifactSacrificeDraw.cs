using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>
/// "Sacrifice this artifact: Draw a card" with or without mana and tap costs (CR 602.1, 602.2). Costs are paid
/// as the ability is activated (CR 602.2b applying 601.2h), once, by the player who activates it, and
/// the ability resolves on its own (CR 113.7a): what it does as it resolves is the draw, for the
/// player who controls it as it resolves (CR 109.5). The artifact it came from may have come back
/// since, as a new object (CR 400.7), and a copy of the ability pays nothing (CR 707.10); nothing
/// here sacrifices the source again as it resolves.
/// </summary>
internal static class ArtifactSacrificeDraw
{
    /// <summary>The printed ability, costs in printed order (CR 602.1). Mana, tap and sacrifice are the
    /// parsed leaves, so the mana keeps its spelling and the sacrifice its printed reference.</summary>
    internal static ActivatedAbilityDef Definition(CostDef.Mana mana, CostDef.TapSelf tap, CostDef.SacrificeSelf sacrifice, int cards)
    {
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(tap);
        ArgumentNullException.ThrowIfNull(sacrifice);
        return Definition(Seq.Of<CostDef>(mana, tap, sacrifice), cards);
    }

    internal static ActivatedAbilityDef Definition(CostDef.SacrificeSelf sacrifice, int cards)
    {
        ArgumentNullException.ThrowIfNull(sacrifice);
        return Definition(Seq.Of<CostDef>(sacrifice), cards);
    }

    internal static ActivatedAbilityDef Definition(Seq<CostDef> costs, int cards)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cards, 1);
        return new ActivatedAbilityDef(costs, default, new EffectDef.Draw(QuantityDef.Of(cards)), TimingDef.AnyTime);
    }

    /// <summary>The ability on <paramref name="artifact"/>, controlled by <paramref name="owner"/> when it is built.
    /// <paramref name="printedLine"/> is the line as printed.</summary>
    internal static ActivatedAbility Bind(
        Permanent artifact, Player owner, CostDef.Mana mana, CostDef.TapSelf tap, CostDef.SacrificeSelf sacrifice, int cards,
        string printedLine)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentException.ThrowIfNullOrEmpty(printedLine);
        return Definition(mana, tap, sacrifice, cards).Bind(artifact, owner, printedLine);
    }
}
