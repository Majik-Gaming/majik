using Majik.Core.CardData.Defined;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>The original factory entry points for the typed Stormbreath Dragon definition.</summary>
public static class StormbreathDragonFactory
{
    public const string CardName = StormbreathDragon.CardName;
    public const string PrintedManaCost = StormbreathDragon.ManaCost;
    public const int Power = StormbreathDragon.Power;
    public const int Toughness = StormbreathDragon.Toughness;
    public const string MonstrosityCost = StormbreathDragon.MonstrosityCost;
    public const int MonstrosityCounters = StormbreathDragon.MonstrosityCount;

    public static Creature Create(Player owner) => StormbreathDragon.Create(owner);

    public static Creature Create(Player owner, ContinuousEffectsService? effects) => Create(owner);
}
