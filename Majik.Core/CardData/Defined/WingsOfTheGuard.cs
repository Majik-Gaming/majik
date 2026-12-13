using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Wings of the Guard ({1}{W}): "Flying" and "Melee". The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class WingsOfTheGuard
{
    public const string CardName = "Wings of the Guard";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{1}{W}", 1, 1)
        .WithSubtype(CardSubtype.Bird)
        .WithKeyword("Flying")
        .WithKeyword("Melee");
}
