using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefDoesNotUntapNextStepCase : RecordCase<EffectDef.DoesNotUntapNextStep>
{
    protected override EffectDef.DoesNotUntapNextStep Make() => new(new Affected.Target(0)) { TapFirst = true, Subject = "that creature" };

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DoesNotUntapNextStep(new Affected.Target(1)) { TapFirst = true, Subject = "that creature" },
        new EffectDef.DoesNotUntapNextStep(new Affected.Target(0)) { Subject = "that creature" },
        new EffectDef.DoesNotUntapNextStep(new Affected.Target(0)) { TapFirst = true, Subject = "it" },
        new EffectDef.DoesNotUntapNextStep(new Affected.Target(0)) { TapFirst = true, Yours = true, Subject = "that creature" },
    ];
}
