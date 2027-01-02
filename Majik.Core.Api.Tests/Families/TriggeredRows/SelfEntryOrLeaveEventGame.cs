using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfEntryOrLeaveEventGame : TriggerEventGame
{
    private readonly SelfEntryEventGame _entry = new();
    private readonly SelfLeavesEventGame _leave = new();

    internal override string Id => SelfEntryOrLeaveRow.Name;
    internal override string? CannotChangeSource => _leave.CannotChangeSource;
    internal override bool ItNamesSource => true;
    internal override string? CopyEntersAgain(string head) => _entry.CopyEntersAgain(head);
    internal override IReadOnlyList<string> Heads => ["When this creature enters or leaves the battlefield"];
    internal override bool PlaysPrintedHead(string head) =>
        head == "When this artifact enters or leaves the battlefield" || base.PlaysPrintedHead(head);
    internal override int Halves => 2;

    internal override ZoneType StartsIn(int half) => half == 0 ? _entry.SourceStartsIn : _leave.SourceStartsIn;

    internal override Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        half == 0 ? _entry.Cause(game, you, source, head, watch) : _leave.Cause(game, you, source, head, watch);

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(0, game, you, source, head, watch);
}
