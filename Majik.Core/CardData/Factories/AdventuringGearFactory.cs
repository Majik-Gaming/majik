using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>Adventuring Gear uses the printed trigger frame for the game and its copies (CR 603.3, 113.7a).</summary>
[CardName("Adventuring Gear")]
public static class AdventuringGearFactory
{
    public const string CardName = "Adventuring Gear";
    public const string Slug = "adventuring-gear";
    public const string Cost = "{1}";
    public const string EquipCost = "{1}";

    /// <summary>Layer 7c +P/+T magnitude granted to the equipped creature on
    /// each landfall (CR 613.1g).</summary>
    public const int PumpAmount = 2;

    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Artifact)CardDefinitionFactory.Build(definition, owner);
        var landfall = new TriggeredAbilityDef(new TriggerDef.LandEntersUnderYourControl(),
            new EffectDef.ModifyPt(new Affected.AttachedHost(Attachment.Equipped),
                new QuantityDef.Fixed(PumpAmount), new QuantityDef.Fixed(PumpAmount), DurationDef.UntilEndOfTurn))
        { Word = "Landfall" };
        card.AddAbility(landfall.Build(card, owner));
        card.AddAbility(new EquipActivatedAbility(source: card, cost: EquipCost));
        return card;
    }
}
