using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.4c — a delirium modifier alongside trample and the printed combat-damage trigger.</summary>
[CardName("Grim Flayer")]
public static class GrimFlayerFactory
{
    public const string CardName = "Grim Flayer";
    public const int SurveilCount = 3;
    public const int DeliriumThreshold = 4;

    private static readonly CardData.Definitions.CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource("grim-flayer");

    private static readonly TriggeredAbilityDef Surveils = new(
        new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, "this creature"),
        new EffectDef.LibraryLook(LibraryOperation.Surveil, new QuantityDef.Fixed(SurveilCount)));

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => IsDeliriumActive(ctx.You) ? 2 : 0) with
        {
            PaymentRead = PaymentCharacteristicRead.Graveyard,
        });

        card.AddAbility(new KeywordAbility("Trample", card, owner));
        card.AddAbility(Surveils.Build(card, owner));
        return card;
    }

    public static bool IsDeliriumActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return TarmogoyfFactory.CountDistinctCardTypes(
            controller.Zones.Graveyard.GetCards()) >= DeliriumThreshold;
    }
}
