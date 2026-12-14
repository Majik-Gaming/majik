using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Depthshaker Titan ({5}{R}{R}): "When this creature enters, any number of target noncreature artifacts you
/// control become 3/3 artifact creatures. Sacrifice them at the beginning of the next end step." and "Each
/// artifact creature you control has melee, trample, and haste." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class DepthshakerTitan
{
    public const string CardName = "Depthshaker Titan";

    private static readonly ObjectFilter ArtifactCreatures =
        ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{5}{R}{R}", 5, 5)
        .WithType(CardType.Artifact)
        .WithSubtype(CardSubtype.Robot)
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.BecomeArtifactCreatures(new Affected.Target(0, Distributive: true), 3, 3),
                new EffectDef.SacrificeAtNextEndStep(new Affected.Target(0, Distributive: true)))),
            Seq.Of(new TargetSpec(
                Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & !ObjectFilter.Is(CardType.Creature)
                    & ObjectFilter.YouControl),
                0, int.MaxValue, TargetRules.None) { Description = "any number of target noncreature artifacts you control" })))
        .WithAbility(new StaticKeywordGrant(ArtifactCreatures, "Melee"))
        .WithAbility(new StaticKeywordGrant(ArtifactCreatures, "Trample"))
        .WithAbility(new StaticKeywordGrant(ArtifactCreatures, "Haste"));
}
