using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Cloud Key ({3} Artifact):
/// "As this artifact enters, choose artifact, creature, enchantment, instant, or sorcery." and
/// "Spells you cast of the chosen type cost {1} less to cast."
/// The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// <para>
/// The two lines are a linked pair (CR 607.2d): the first is a replacement effect (CR 614.12) that asks
/// the controller as the Key enters and writes the card type on that object; the second reads it from the
/// Key each time a spell is priced (CR 601.2f). A Key that left and came back is a new object and chooses
/// again (CR 400.7), and a copy chooses for itself (CR 707.2).
/// </para>
/// </summary>
[CardName("Cloud Key")]
public static partial class CloudKeyFactory
{
    public const string CardName = "Cloud Key";

    public static CardDefinition Definition { get; } = Build();

    private static CardDefinition Build()
    {
        var card = CardDefinition.Artifact(CardName, "{3}");
        foreach (var ability in CostModifierFamily.ReadChosenTypePrinted(
            1, "As this artifact enters, choose artifact, creature, enchantment, instant, or sorcery.",
            2, "Spells you cast of the chosen type cost {1} less to cast."))
            card.WithAbility(ability);
        return card;
    }

    /// <summary>The card type chosen as <paramref name="cloudKey"/> entered, or null when none was.</summary>
    public static CardType? GetChosenType(Artifact cloudKey)
    {
        ArgumentNullException.ThrowIfNull(cloudKey);
        return cloudKey.ChoicesMade?.CardType;
    }
}
