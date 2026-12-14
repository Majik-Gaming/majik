using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Glory to the Empire! ({5}{R}): "When this enchantment enters, create a number of 2/1 red Klingon Warrior
/// creature tokens with haste equal to the number of opponents you have." and "Creatures you control have melee." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class GloryToTheEmpire
{
    public const string CardName = "Glory to the Empire!";

    public static CardDefinition Definition { get; } = CardDefinition.Enchantment(CardName, "{5}{R}")
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
            new EffectDef.CreateCreatureTokens(new QuantityDef.Opponents(), 2, 1, ManaColor.Red,
                Seq.Of(CardSubtype.Klingon, CardSubtype.Warrior), Seq.Of("Haste"))))
        .WithAbility(new StaticKeywordGrant(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl, "Melee"));
}
