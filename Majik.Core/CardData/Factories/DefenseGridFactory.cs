using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

[CardName("Defense Grid")]
public static class DefenseGridFactory
{
    public const string CardName = "Defense Grid";
    public const string Slug = "defense-grid";

    private static readonly CostModifierDef Tax = new(
        ModifierLifetime.Battlefield, AffectedCaster.Any, CostCondition.OutsideCastersTurn,
        CostOperation.Increase, Generic: 3)
    {
        SourceParagraph = new(1, "Each spell costs {3} more to cast except during its controller's turn."),
    };

    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Artifact)CardDefinitionFactory.Build(definition, owner);
        Tax.Materialize(new FrameBuildContext(card, faceOrdinal: 0) { SourceParagraph = Tax.SourceParagraph });
        return card;
    }
}
