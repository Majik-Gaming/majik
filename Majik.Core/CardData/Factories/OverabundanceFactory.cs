using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

[CardName("Overabundance")]
public static class OverabundanceFactory
{
    private static readonly ObjectFilter Land = ObjectFilter.Is(CardType.Land);

    public static Enchantment Create(Player owner)
    {
        var card = new Enchantment("Overabundance", "{1}{R}{G}");
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(new TappedForManaAbility(card, owner,
            static (_, mana) => mana.Source is Permanent p && TapFacts.Matches(Land, p, mana.As),
            static (_, mana) => TriggeredManaAbility.OneOfProduced(mana),
            rider: static (trigger, mana) =>
            {
                // CR 734.1: an ordinary damage rider is reversible. A replacement
                // may consume a shield or redirect damage to a permanent.
                var replacements = mana.Player.Game?.Services.Replacements;
                var reversible = replacements is null
                    || (replacements.Registered<DamageIntent>().Count == 0
                        && replacements.Registered<LifeLossIntent>().Count == 0
                        && replacements.Registered<LifeGainIntent>().Count == 0
                        && replacements.Registered<PlayerCounterAddIntent>().Count == 0);
                Fx.DealDamageFrom(trigger.Source, mana.Player, 1);
                return reversible;
            }) { DealsDamagePerLandTap = true });
        return card;
    }
}
