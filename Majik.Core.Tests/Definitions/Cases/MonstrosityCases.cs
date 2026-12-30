using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefMonstrosityCase : RecordCase<EffectDef.Monstrosity>
{
    protected override EffectDef.Monstrosity Make() => new(3);
    internal override IEnumerable<object> Different() => [new EffectDef.Monstrosity(0), new EffectDef.Monstrosity(2)];
    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EffectDef.Monstrosity(-1))];
}

internal sealed class TriggerDefBecomesMonstrousSelfCase : RecordCase<TriggerDef.BecomesMonstrousSelf>
{
    protected override TriggerDef.BecomesMonstrousSelf Make() => new();
}

internal sealed class EffectDefDealDamageByOpponentsHandSizeCase : RecordCase<EffectDef.DealDamageByOpponentsHandSize>
{
    protected override EffectDef.DealDamageByOpponentsHandSize Make() => new();
}

internal sealed class FixedMonstrosityDefCase : FrameCase<FixedMonstrosityDef>
{
    protected override FixedMonstrosityDef Make() => new("{5}{R}{R}", 3);
    internal override IEnumerable<object> Different() => [new FixedMonstrosityDef("{5}{R}{R}", 2), new FixedMonstrosityDef("{3}{W}{W}", 3)];

    protected override Shown<BuiltAbility> Built(FixedMonstrosityDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame.Activation));

    protected override Shown<CopySighting> OnACopy(FixedMonstrosityDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame.Activation));
}

internal sealed class ProtectionDefCase : FrameCase<ProtectionDef>
{
    protected override ProtectionDef Make() => new("Demons");
    internal override IEnumerable<object> Different() => [new ProtectionDef("Dragons")];
    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new ProtectionDef("red"))];

    private static readonly CopyReading Protection = new("its own protection",
        (copy, _) => copy.EffectiveAbilities.OfType<ProtectionAbility>().Select(ability => (object?)ability.Quality));

    protected override Shown<BuiltAbility> Built(ProtectionDef frame) => Shown<BuiltAbility>.Of(
        BuiltAbility.Of<KeywordAbility>(ability => ability.Keyword, $"Protection from {frame.Text}"),
        BuiltAbility.Of<ProtectionAbility>(ability => ability.Quality, frame.Text.ToLowerInvariant()));

    protected override Shown<CopySighting> OnACopy(ProtectionDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Protection, frame.Text.ToLowerInvariant()));
}

internal sealed class ColorProtectionDefCase : FrameCase<ColorProtectionDef>
{
    protected override ColorProtectionDef Make() => new(ManaColor.White);
    internal override IEnumerable<object> Different() => [new ColorProtectionDef(ManaColor.Red)];
    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new ColorProtectionDef(ManaColor.Generic))];

    private static readonly CopyReading Protection = new("its own color protection",
        (copy, _) => copy.EffectiveAbilities.OfType<ProtectionAbility>().Select(ability => (object?)ability.Quality));

    protected override Shown<BuiltAbility> Built(ColorProtectionDef frame)
    {
        var quality = frame.Color.ToString().ToLowerInvariant();
        return Shown<BuiltAbility>.Of(
            BuiltAbility.Of<KeywordAbility>(ability => ability.Keyword, $"Protection from {quality}"),
            BuiltAbility.Of<ProtectionAbility>(ability => ability.Quality, quality));
    }

    protected override Shown<CopySighting> OnACopy(ColorProtectionDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Protection, frame.Color.ToString().ToLowerInvariant()));
}
