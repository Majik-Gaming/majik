using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Vivien's Stampede ({4}{G}{G}): "Each creature you control gains vigilance, trample, and melee until end of
/// turn." and "At the beginning of the next main phase this turn, draw a card for each player who was dealt
/// combat damage this turn." The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class ViviensStampede
{
    public const string CardName = "Vivien's Stampede";

    public static CardDefinition Definition { get; } = CardDefinition.Sorcery(CardName, "{4}{G}{G}")
        .Spell(static _ => { }, new EffectDef.Sequence(Seq.Of<EffectDef>(
            EffectDef.Grant(
                new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), distributive: true),
                "vigilance", "trample", "melee"),
            new EffectDef.AtNextMainPhase(new EffectDef.Draw(new QuantityDef.PlayersDealtCombatDamageThisTurn())))));
}
