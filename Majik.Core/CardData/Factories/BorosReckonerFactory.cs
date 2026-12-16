using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>Boros Reckoner, a 3/3 Minotaur Wizard: "{R/W}: This creature gains first strike until end of turn." (CR 702.7, 611.2c)
/// and a damage-received trigger. It has no first strike of its own.</summary>
[CardName("Boros Reckoner")]
public static class BorosReckonerFactory
{
    public static Creature Create(Player owner) =>
        Create(owner, triggers: null);

    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: "Boros Reckoner",
            manaCost: "{R/W}{R/W}{R/W}",
            power: 3,
            toughness: 3,
            supertypes: null,
            subtypes: new[] { CardSubtype.Minotaur, CardSubtype.Wizard });
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(SelfKeywordGrantFamily.Printed(card, owner, "{R/W}", "First strike", "This creature"));

        var trigger = new BorosReckonerTrigger(card, owner);
        card.AddAbility(trigger);
        triggers?.RegisterTriggeredAbility(trigger);

        return card;
    }
}

public sealed class BorosReckonerTrigger(ICard source, Player controller)
    : DamageReceivedTrigger(source, controller, TargetSpec.AnyTarget());
