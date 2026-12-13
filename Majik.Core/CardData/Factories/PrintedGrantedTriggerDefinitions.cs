using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

[CardName("Co-Option Adjutant")]
public static partial class CoOptionAdjutantDefinition
{
    public static CardDefinition Definition { get; } = CardDefinition.Creature("Co-Option Adjutant", "{3}{U}", 3, 3)
        .WithType(CardType.Artifact)
        .WithSubtype(CardSubtype.Borg)
        .WithAbility(new GrantedCombatHit(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Is(CardType.Creature)
            & ObjectFilter.YouControl, 1));
}
