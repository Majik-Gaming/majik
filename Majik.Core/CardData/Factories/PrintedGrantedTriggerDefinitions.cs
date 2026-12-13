using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

file static class PrintedGrantedTriggerDefinitions
{
    internal static readonly ObjectFilter ControlledArtifactCreatures =
        ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
}

[CardName("Co-Option Adjutant")]
public static partial class CoOptionAdjutantDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Co-Option Adjutant", "{3}{U}", 3, 3)
        .WithType(CardType.Artifact)
        .WithSubtype(CardSubtype.Borg)
        .WithAbility(new GrantedCombatHit(PrintedGrantedTriggerDefinitions.ControlledArtifactCreatures, new CombatHitConsequence.Draw(1)));
}

[CardName("Supplementation Node")]
public static partial class SupplementationNodeDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Supplementation Node", "{2}{W}", 2, 2)
        .WithType(CardType.Artifact)
        .WithSubtype(CardSubtype.Borg)
        .WithAbility(new GrantedCombatHit(PrintedGrantedTriggerDefinitions.ControlledArtifactCreatures,
            new CombatHitConsequence.PlusOnePlusOneCounter()));
}
