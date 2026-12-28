using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Custodi Soulcaller ({1}{W}{W}): "Melee" and "Whenever this creature attacks, return target creature card with
/// mana value X or less from your graveyard to the battlefield, where X is the number of players you attacked
/// this combat." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class CustodiSoulcaller
{
    public const string CardName = "Custodi Soulcaller";

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, "{1}{W}{W}", 1, 2)
        .WithSubtypes(CardSubtype.Human, CardSubtype.Cleric)
        .WithKeyword("Melee")
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"),
            new EffectDef.ReturnFromGraveyard(new Affected.Target(0), new ReturnTo.Battlefield()),
            Seq.Of(GraveyardTargetPhrase.Describe(new TargetSpec(new GraveyardManaValueSelector(
                new ZoneSelector(ZoneType.Graveyard, ObjectFilter.OwnedByYou & ObjectFilter.Is(CardType.Creature)),
                new QuantityDef.PlayersAttackedThisCombat()), 1, 1, TargetRules.None)))));
}
