using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Fang of the Pack ({5}{G}): "Melee" and "At the beginning of combat on your turn, another target creature you
/// control gains melee until end of turn." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class FangOfThePack
{
    public const string CardName = "Fang of the Pack";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{5}{G}", 5, 3)
        .WithSubtype(CardSubtype.Wolf)
        .WithKeyword("Melee")
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.BeginningOfCombat),
            EffectDef.Grant(new Affected.Target(0), "Melee"),
            Seq.Of(new TargetSpec(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1,
                new TargetRules(NotItsSource: true)) { Description = "another target creature you control" })));
}
