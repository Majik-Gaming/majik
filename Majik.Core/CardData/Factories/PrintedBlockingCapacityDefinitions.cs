using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

[CardName("Anurid Swarmsnapper")]
public static partial class AnuridSwarmsnapperDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Anurid Swarmsnapper", "{2}{G}", 1, 4)
        .WithSubtypes(CardSubtype.Frog, CardSubtype.Beast)
        .WithKeyword("Reach")
        .Activated(static cost => cost.Mana("{1}{G}"), static _ => { },
            new EffectDef.BlockCapacityThisTurn(new Affected.ThisObject(), 1));
}

[CardName("Foriysian Brigade")]
public static partial class ForiysianBrigadeDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Foriysian Brigade", "{3}{W}", 2, 4)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Soldier)
        .WithAbility(RuleEffects.AdditionalBlocks(Selector.Source, 1));
}

[CardName("Luminous Guardian")]
public static partial class LuminousGuardianDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Luminous Guardian", "{3}{W}", 1, 4)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Nomad)
        .WithAbility(new PrintedTransformCreatureFaces.PrintedActivation(
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{W}")), default,
                EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(0), QuantityDef.Of(1)), TimingDef.AnyTime),
            "{W}: This creature gets +0/+1 until end of turn."))
        .WithAbility(new PrintedTransformCreatureFaces.PrintedActivation(
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{2}")), default,
                new EffectDef.BlockCapacityThisTurn(new Affected.ThisObject(), 1), TimingDef.AnyTime),
            "{2}: This creature can block an additional creature this turn."));
}

[CardName("Mounted Archers")]
public static partial class MountedArchersDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Mounted Archers", "{3}{W}", 2, 3)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Soldier, CardSubtype.Archer)
        .WithKeyword("Reach")
        .Activated(static cost => cost.Mana("{W}"), static _ => { },
            new EffectDef.BlockCapacityThisTurn(new Affected.ThisObject(), 1));
}

[CardName("Two-Headed Giant of Foriys")]
public static partial class TwoHeadedGiantOfForiysDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Two-Headed Giant of Foriys", "{4}{R}", 4, 4)
        .WithSubtype(CardSubtype.Giant)
        .WithKeyword("Trample")
        .WithAbility(RuleEffects.AdditionalBlocks(Selector.Source, 1));
}

[CardName("Wall of Glare")]
public static partial class WallOfGlareDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Wall of Glare", "{1}{W}", 0, 5)
        .WithSubtype(CardSubtype.Wall)
        .WithKeyword("Defender")
        .WithAbility(RuleEffects.UnlimitedBlocks(Selector.Source));
}
