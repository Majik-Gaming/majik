using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Defined;

[CardName(CardName)]
public static partial class StormbreathDragon
{
    public const string CardName = "Stormbreath Dragon";
    internal const string ManaCost = "{3}{R}{R}";
    internal const int Power = 4;
    internal const int Toughness = 4;
    internal const string MonstrosityCost = "{5}{R}{R}";
    internal const int MonstrosityCount = 3;

    public static CardDefinition Definition { get; } = CardDefinition.Creature(CardName, ManaCost, Power, Toughness)
        .WithSubtype(CardSubtype.Dragon)
        .WithKeyword("Flying")
        .WithKeyword("Haste")
        .WithAbility(new ColorProtectionDef(ManaColor.White))
        .WithAbility(new FixedMonstrosityDef(MonstrosityCost, MonstrosityCount))
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.BecomesMonstrousSelf(), new EffectDef.DealDamageByOpponentsHandSize()));
}
