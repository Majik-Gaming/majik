using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Skyhunter Strike Force ({2}{W}): "Flying", "Melee" and "Lieutenant — As long as you control your commander,
/// other creatures you control have melee." Your commander is one you own (CR 903.3). The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class SkyhunterStrikeForce
{
    public const string CardName = "Skyhunter Strike Force";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{2}{W}", 2, 2)
        .WithSubtypes(CardSubtype.Cat, CardSubtype.Knight)
        .WithKeyword("Flying")
        .WithKeyword("Melee")
        .WithAbility(new StaticKeywordGrant(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other
                & ObjectFilter.YouControlA(new ObjectFilter.IsCommander() & ObjectFilter.OwnedByYou),
            "Melee"));
}
