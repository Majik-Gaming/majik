using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Menagerie Liberator ({3}{G}): "Trample" and "Melee". The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class MenagerieLiberator
{
    public const string CardName = "Menagerie Liberator";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{3}{G}", 3, 2)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Warrior)
        .WithKeyword("Trample")
        .WithKeyword("Melee");
}
