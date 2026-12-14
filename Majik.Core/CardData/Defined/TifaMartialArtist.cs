using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Tifa, Martial Artist ({1}{R}{G}{W}): "Melee" and "Whenever one or more creatures you control with power 7 or
/// greater deal combat damage to a player, untap all creatures you control. If it's the first combat phase of
/// your turn, there is an additional combat phase after this phase." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class TifaMartialArtist
{
    public const string CardName = "Tifa, Martial Artist";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{1}{R}{G}{W}", 4, 4)
        .WithSupertype(CardSupertype.Legendary)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Monk)
        .WithKeyword("Melee")
        .WithAbility(new TriggeredAbilityDef(
            new TriggerDef.YourCreaturesHitAPlayer(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(7)),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.Untap(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl))),
                new EffectDef.AdditionalCombatIfFirst()))));
}
