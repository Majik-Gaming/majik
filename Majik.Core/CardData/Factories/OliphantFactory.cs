using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>Oliphaunt uses the printed trigger frame for the game and its copies (CR 603.3, 113.7a).</summary>
[CardName("Oliphaunt")]
public static class OliphantFactory
{
    public const string CardName = "Oliphaunt";
    public const string PrintedManaCost = "{5}{R}";
    public const int Power = 6;
    public const int Toughness = 4;
    public const string CyclingCost = "{1}";

    /// <summary>Power boost applied by the attack trigger.</summary>
    public const int AttackPumpPower = 2;

    /// <summary>Toughness boost applied by the attack trigger (zero).</summary>
    public const int AttackPumpToughness = 0;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Elephant });

        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility("Trample", card, owner));
        var otherCreature = new TargetSpec(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
            1, 1, new TargetRules(NotItsSource: true));
        var attack = new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(AttackPumpPower),
                    new QuantityDef.Fixed(AttackPumpToughness), DurationDef.UntilEndOfTurn),
                new EffectDef.GrantKeywords(new Affected.Target(0), Seq.Of(new AbilityDef.Keyword("Trample")),
                    DurationDef.UntilEndOfTurn))),
            Seq.Of(TargetPhraseFamily.Describe(otherCreature)));
        card.AddAbility(attack.Build(card, owner));

        TypedCyclingFactory.Build(
            source: card,
            cycleCost: new ManaCostCost(CyclingCost),
            predicate: c => c.HasSubtype(CardSubtype.Mountain),
            typedKeyword: "Mountaincycling",
            kindLabel: "Mountain card");

        return card;
    }
}
