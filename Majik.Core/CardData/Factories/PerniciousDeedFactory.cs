using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Pernicious Deed (Apocalypse, reprinted in
/// Time Spiral / Commander products). Enchantment — {1}{B}{G}.
/// Oracle text:
///
///   "{X}, Sacrifice Pernicious Deed: Destroy each artifact, creature,
///    and enchantment with mana value X or less."
///
/// The activated ability is one <see cref="ActivatedAbilityDef"/> record: its
/// costs are paid as it is activated (CR 602.2b, 701.21a), its effect resolves
/// with the announced X (CR 107.3), and the bot reads the same record to
/// choose X.
/// </summary>
[CardName("Pernicious Deed")]
public static class PerniciousDeedFactory
{
    private const string Line =
        "{X}, Sacrifice this enchantment: Destroy each artifact, creature, and enchantment with mana value X or less.";

    private static readonly ActivatedAbilityDef Sweep = new(
        Seq.Of<CostDef>(new CostDef.Mana("{X}"), CostDef.SacrificeSelf.ThisEnchantment),
        default,
        new EffectDef.Destroy(new Affected.Each(Selector.Permanents(
                ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Creature)
                | ObjectFilter.Is(CardType.Enchantment)), distributive: true)
            { ManaValue = new ManaValueBound(QuantityDef.AnnouncedX, AtLeast: false) }),
        TimingDef.AnyTime);

    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment("Pernicious Deed", "{1}{B}{G}");
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(Sweep.Bind(card, owner, Line));
        return card;
    }
}
