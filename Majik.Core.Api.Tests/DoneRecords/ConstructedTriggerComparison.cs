using Majik.Core.Abilities;

namespace Majik.Core.Api.Tests.DoneRecords;

internal sealed class ConstructedTriggerComparison : IConstructedLineComparison
{
    public int Order => 20;

    public void Compare(ConstructedLineBuild build, ConstructedLineReport report)
    {
        if (build.PrimaryRecord is not { } primary) return;
        var found = ConstructedTriggers.Check(build.Row, build.Card, primary, build.Consumed, claimLine: build.Claim);
        report.Problems.AddRange(found.Problems);
        build.Replay.AddRange(found.Replay);
        build.UncheckedFaces.UnionWith(found.UncheckedFaces);
        foreach (var (kind, count) in found.Compared) report.CountCompared(kind, count);
        foreach (var (kind, count) in found.NotCompared) report.CountNotCompared(kind, count);

        if (build.ChangedRecord is not null && build.EmbeddedRecord is { } embedded)
            report.Problems.AddRange(ConstructedTriggers.Check(build.Row, build.Card, embedded,
                new HashSet<IAbility>(ReferenceEqualityComparer.Instance), claimLine: build.Claim).Problems);
    }
}
