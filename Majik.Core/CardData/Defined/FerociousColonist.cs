using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Ferocious Colonist ({1}{R}): "Double strike" and "Melee". The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class FerociousColonist
{
    public const string CardName = "Ferocious Colonist";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{1}{R}", 0, 1)
        .WithSubtypes(CardSubtype.Klingon, CardSubtype.Citizen)
        .WithKeyword("Double strike")
        .WithKeyword("Melee");
}
