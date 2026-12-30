using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OffBattlefieldCharacteristicsDefCase : FrameCase<OffBattlefieldCharacteristicsDef>
{
    protected override OffBattlefieldCharacteristicsDef Make() =>
        new(Seq.Of(CardType.Creature), Seq.Of(CardSubtype.Insect), 1, 1);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Types = Seq.Of(CardType.Artifact, CardType.Creature) },
        Make() with { Subtypes = Seq.Of(CardSubtype.Elf) },
        Make() with { Power = 2 },
        Make() with { Toughness = 2 },
    ];

    protected override Shown<BuiltAbility> Built(OffBattlefieldCharacteristicsDef frame) =>
        Shown<BuiltAbility>.Nothing("off-battlefield characteristics are installed on the card");

    protected override Shown<CopySighting> OnACopy(OffBattlefieldCharacteristicsDef frame) =>
        Shown<CopySighting>.Nothing("a battlefield copy uses only the card's battlefield characteristics");
}

internal sealed class SacrificeOneCase : RecordCase<EffectDef.SacrificeOne>
{
    protected override EffectDef.SacrificeOne Make() => new(CardType.Creature, Optional: true);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Type = CardType.Artifact },
        Make() with { Optional = false },
    ];
}

internal sealed class RepeatWhileCase : RecordCase<EffectDef.RepeatWhile>
{
    protected override EffectDef.RepeatWhile Make() =>
        new(new EffectDef.Draw(QuantityDef.Of(1)), new EffectDef.Mill(new Drawers.You(), QuantityDef.Of(1)),
            new ActionResultCondition(ObjectFilter.Is(CardSubtype.Insect)),
            new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Loyalty, 1));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Before = new EffectDef.Draw(QuantityDef.Of(2)) },
        Make() with { Action = new EffectDef.Mill(new Drawers.You(), QuantityDef.Of(2)) },
        Make() with { Condition = new ActionResultCondition(ObjectFilter.Is(CardSubtype.Elf)) },
        Make() with { OnMatch = new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Loyalty, 2) },
    ];
}
