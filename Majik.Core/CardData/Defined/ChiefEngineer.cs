using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Defined;

[CardName(CardName)]
public static partial class ChiefEngineer
{
    public const string CardName = "Chief Engineer";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{1}{U}", 1, 3)
        .WithSubtypes(CardSubtype.Vedalken, CardSubtype.Artificer)
        .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
            Selector.CardsIn(ZoneType.Stack, ObjectFilter.YouControl & ObjectFilter.Is(CardType.Artifact)),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Convoke")))));
}
