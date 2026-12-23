using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Diamond Pick-Axe ({R}): "Indestructible" (CR 702.12), "Equipped creature gets +1/+1 and has "Whenever this creature attacks,
/// create a Treasure token."" and "Equip {2}" (CR 702.6). The granted trigger is the equipped creature's (CR 113.8). Written by
/// hand because the indestructible line has no generated form.
/// </summary>
[CardName(CardName)]
public static partial class DiamondPickAxe
{
    public const string CardName = "Diamond Pick-Axe";

    public static CardDefinition Definition { get; } = CardDefinition.Artifact(CardName, "{R}")
        .WithSubtypes(CardSubtype.Equipment)
        .WithAbility(new AbilityDef.Keyword("Indestructible"))
        .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
            new LayerPart.PtModify(PtFormula.Of(1, 1)),
            new LayerPart.Abilities(AbilityChange.Add(new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"),
                new EffectDef.CreatePredefinedTokens(new QuantityDef.Fixed(1), PredefinedToken.Treasure)))))))
        .WithAbility(new EquipDef("{2}"));
}
