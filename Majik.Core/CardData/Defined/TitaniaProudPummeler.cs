using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Titania, Proud Pummeler ({3}{R}): "First strike", "Melee" and "Other creatures you control have melee." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class TitaniaProudPummeler
{
    public const string CardName = "Titania, Proud Pummeler";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{3}{R}", 3, 3)
        .WithSupertype(CardSupertype.Legendary)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Villain)
        .WithKeyword("First strike")
        .WithKeyword("Melee")
        .WithAbility(new StaticKeywordGrant(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other, "Melee"));
}
