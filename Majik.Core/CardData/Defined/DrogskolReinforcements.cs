using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Drogskol Reinforcements ({3}{W}): "Melee", "Other Spirits you control have melee." and "Prevent all noncombat
/// damage that would be dealt to Spirits you control." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class DrogskolReinforcements
{
    public const string CardName = "Drogskol Reinforcements";

    private static readonly ObjectFilter YourSpirits = ObjectFilter.Is(CardSubtype.Spirit) & ObjectFilter.YouControl;

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{3}{W}", 2, 2)
        .WithSubtypes(CardSubtype.Spirit, CardSubtype.Soldier)
        .WithKeyword("Melee")
        .WithAbility(new StaticKeywordGrant(YourSpirits & ObjectFilter.Other, "Melee"))
        .WithAbility(new StaticDamagePreventionDef(new(DamageEndpoint.Any,
            new(DamageEndpointKind.Filtered, YourSpirits), DamageKind.Noncombat)));
}
