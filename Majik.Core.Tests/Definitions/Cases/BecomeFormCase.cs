using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefBecomeFormCase : RecordCase<EffectDef.BecomeForm>
{
    protected override EffectDef.BecomeForm Make() => new("this permanent")
    {
        Subtypes = Seq.Of(CardSubtype.Dragon), Power = new QuantityDef.Fixed(5), Toughness = new QuantityDef.Fixed(5), Keywords = Seq.Of("Flying"),
    };

    internal override IEnumerable<object> Different() =>
    [
        Make() with { PrintedReference = "it" },
        Make() with { Type = CardType.Enchantment },
        Make() with { Subtypes = Seq.Of(CardSubtype.Shark) },
        Make() with { Power = new QuantityDef.Fixed(4) },
        Make() with { Toughness = new QuantityDef.Fixed(4) },
        Make() with { Keywords = Seq.Of("Haste") },
        Make() with { Protection = new ProtectionGrantDef("red") },
        Make() with { ProtectionFromThatSpell = true },
        Make() with { Quoted = new AbilityDef.Keyword("Reach") },
        Make() with { UntilEndOfTurn = true },
        Make() with { Subject = new Affected.Target(0) },
        Make() with { Duration = DurationDef.UntilYourNextTurn },
        Make() with { DurationFirst = true },
        Make() with { RepeatsDuration = true },
        Make() with { SaysBaseSize = true },
        Make() with { ExcludesSourceAfterTarget = true },
        Make() with { LosesAbilities = true },
        Make() with { LossAfterSize = true },
        Make() with { AddsTypes = true },
        Make() with { Colors = Seq.Of(ManaColor.Green) },
        Make() with { ArtifactCreature = true },
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new EffectDef.BecomeForm("it") { Subtypes = Seq.Of(CardSubtype.Equipment) })];
}
