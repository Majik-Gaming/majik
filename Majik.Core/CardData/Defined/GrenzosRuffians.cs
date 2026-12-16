using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Grenzo's Ruffians ({2}{R}{R}): "Melee" and "Whenever this creature deals combat damage to an opponent, it
/// deals that much damage to each other opponent." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class GrenzosRuffians
{
    public const string CardName = "Grenzo's Ruffians";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{2}{R}{R}", 2, 2)
        .WithSubtype(CardSubtype.Goblin)
        .WithKeyword("Melee")
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.AnOpponent),
            new EffectDef.DealThatMuchToEachOtherOpponent()));
}
