using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"When this creature enters or dies", or "is put into a graveyard from the battlefield": each event in a game of
/// its own (CR 603.2, 603.6a, 603.10a, 700.4), played as the entry and death rows do.</summary>
internal sealed class SelfEntryOrDeathEventGame : TriggerEventGame
{
    private readonly SelfEntryEventGame _entry = new();
    private readonly SelfDeathEventGame _death = new();

    internal override string Id => "self-entry-or-death";

    internal override string? CannotChangeSource => "CR 400.7: the death half leaves no battlefield source.";

    internal override bool ItNamesSource => true;

    internal override string? CopyEntersAgain(string head) =>
        "CR 104.4b, 707.2: the copy's entry would trigger the entry half of its own ability.";

    internal override IReadOnlyList<string> Heads =>
        ["When this creature enters or dies", "When this creature enters or is put into a graveyard from the battlefield"];

    internal override int Halves => 2;

    internal override ZoneType StartsIn(int half) => half == 0 ? _entry.SourceStartsIn : _death.SourceStartsIn;

    internal override Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        half == 0 ? _entry.Cause(game, you, source, head, watch) : _death.Cause(game, you, source, head, watch);

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(0, game, you, source, head, watch);
}
