using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EntrantAtNextEndStepSacrificeCase : RecordCase<EntrantAtNextEndStep.Sacrifice>
{
    protected override EntrantAtNextEndStep.Sacrifice Make() => new(EntrantAtNextEndStep.SacrificeSubject.It);

    internal override IEnumerable<object> Different() => [new EntrantAtNextEndStep.Sacrifice(EntrantAtNextEndStep.SacrificeSubject.TheCreature)];
}
