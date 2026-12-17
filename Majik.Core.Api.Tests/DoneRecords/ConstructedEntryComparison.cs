using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.DoneRecords;

internal sealed class ConstructedEntryComparison : IConstructedLineComparison
{
    private Player? _seat;
    private ILookup<Card, IReplacementEffect<ZoneMoveIntent>> _installed = null!;
    private int _compared;

    public int Order => 10;

    public void Compare(ConstructedLineBuild build, ConstructedLineReport report)
    {
        if (!ReferenceEquals(_seat, build.Seat))
        {
            _seat = build.Seat;
            _installed = ConstructedEntryReplacements.Index(build.Seat.Game!.Services.Replacements);
        }
        var result = ConstructedEntryReplacements.Check(build.Row, build.Card, _installed[build.Card],
            unconditional: build.Route == "generated definition", claimLine: build.Claim);
        report.Problems.AddRange(result.Problems);
        _compared += result.Compared;
    }

    public void Finish(ConstructedLineReport report) =>
        report.Summaries.Add($"{_compared} tapped-entry lines compared with their installed replacements");
}
