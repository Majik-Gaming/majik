using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.LoseAllAbilities"/> (Project item 350776190).</summary>
internal sealed class EffectDefLoseAllAbilitiesCase : RecordCase<EffectDef.LoseAllAbilities>
{
    private static DurationDef.Conditional Remains => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)));

    private static DurationDef.Conditional Tapped => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.Tapped)));

    protected override EffectDef.LoseAllAbilities Make() => new(new Affected.Target(0), Remains);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.LoseAllAbilities(new Affected.ThisObject(), Remains),
        new EffectDef.LoseAllAbilities(new Affected.Target(0), Tapped),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.LoseAllAbilities(new Affected.Each(Selector.Permanents()), Remains)),
        Refuse(() => new EffectDef.LoseAllAbilities(new Affected.Target(0), null!)),
    ];
}
