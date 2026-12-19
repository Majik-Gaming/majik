using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>A creature token entering under Anointer Priest's controller gains that player 1 life (CR 603.2, 119.3).
/// The engine's printed keyword binder supplies Embalm (CR 702.128).</summary>
[CardName("Anointer Priest")]
public static class AnointerPriestFactory
{
    public const string CardName = "Anointer Priest";
    public const string PrintedManaCost = "{1}{W}";
    public const int Power = 1;
    public const int Toughness = 3;

    private static readonly TriggeredAbilityDef LifeGain = new(
        new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature) & ObjectFilter.Token),
        new EffectDef.GainLife(new QuantityDef.Fixed(1)));

    public static Creature Create(Player owner) =>
        Create(owner, triggers: null);

    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(CardName, PrintedManaCost, Power, Toughness,
            subtypes: [CardSubtype.Human, CardSubtype.Cleric]);
        card.SetOwner(owner);
        card.SetController(owner);

        var lifeGain = LifeGain.Build(card, owner);
        card.AddAbility(lifeGain);
        triggers?.RegisterTriggeredAbility(lifeGain);
        card.AddAbility(new KeywordAbility("Embalm", card, owner));

        return card;
    }
}
