using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>Lathliss creates a Dragon for each qualifying entry and pumps the Dragons the ability's controller
/// controls as the ability resolves (CR 603.3a, 603.6a, 608.2h, 613.4c).</summary>
[CardName("Lathliss, Dragon Queen")]
public static class LathlissDragonQueenFactory
{
    public const string CardName = "Lathliss, Dragon Queen";
    public const string Slug = "lathliss-dragon-queen";

    private const string PumpLine = "{1}{R}: Dragons you control get +1/+0 until end of turn.";

    private static readonly TriggeredAbilityDef DragonEnters = new(
        new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon) & !ObjectFilter.Token, Another: true),
        new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 5, 5, ManaColor.Red, Seq.Of(CardSubtype.Dragon), Seq.Of("Flying")));

    private static readonly ActivatedAbilityDef Pump = new(
        Seq.Of<CostDef>(new CostDef.Mana("{1}{R}")), default,
        new EffectDef.ModifyPt(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardSubtype.Dragon) & ObjectFilter.YouControl)),
            QuantityDef.Of(1), QuantityDef.Of(0), DurationDef.UntilEndOfTurn), TimingDef.AnyTime);

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = (Creature)CardDefinitionFactory.Build(CardDefinitionLoader.FromEmbeddedResource(Slug), owner);
        card.AddAbility(new KeywordAbility("Flying", card, owner));
        card.AddAbility(DragonEnters.Build(card, owner));
        card.AddAbility(Pump.Bind(card, owner, PumpLine));
        return card;
    }
}
