using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Deputized Protester ({2}{R}): "Menace" and "Melee". The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class DeputizedProtester
{
    public const string CardName = "Deputized Protester";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{2}{R}", 2, 1)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Warrior)
        .WithKeyword("Menace")
        .WithKeyword("Melee");
}
