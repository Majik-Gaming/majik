using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Adriana, Captain of the Guard ({3}{R}{W}): "Melee" and "Other creatures you control have melee." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class AdrianaCaptainOfTheGuard
{
    public const string CardName = "Adriana, Captain of the Guard";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{3}{R}{W}", 4, 4)
        .WithSupertype(CardSupertype.Legendary)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Knight)
        .WithKeyword("Melee")
        .WithAbility(new StaticKeywordGrant(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other, "Melee"));
}
