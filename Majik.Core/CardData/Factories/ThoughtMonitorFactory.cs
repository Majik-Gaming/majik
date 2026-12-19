using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>Thought Monitor has affinity for artifacts and flying, and draws two cards as its enters trigger resolves
/// (CR 702.41, 702.9, 603.6a, 121.2).</summary>
[CardName("Thought Monitor")]
public static class ThoughtMonitorFactory
{
    public const string CardName = "Thought Monitor";

    private static readonly CostModifierDef PrintedReduction =
        CostModifierFamily.ReadPrinted(1, "Affinity for artifacts");

    private static readonly CardDefinition Definition = CardDefinition.Creature(CardName, "{6}{U}", 2, 2)
        .WithType(CardType.Artifact)
        .WithSubtypes(CardSubtype.Construct)
        .WithKeyword("Flying")
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"),
            new EffectDef.Draw(new QuantityDef.Fixed(2))));

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Creature)DefinitionBuild.Build(Definition, owner);
        CostModifierFamily.Materialize(card, PrintedReduction);
        card.AddAbility(new KeywordAbility("Affinity", card, owner));
        return card;
    }
}
