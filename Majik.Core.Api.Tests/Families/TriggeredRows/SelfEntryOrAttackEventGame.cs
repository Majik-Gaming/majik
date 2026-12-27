using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever this creature enters or attacks": each event in a game of its own, so one ability triggers once for
/// each and no more (CR 603.2). The entry is played as <see cref="SelfEntryEventGame"/> does, the attack as
/// <see cref="SelfAttackEventGame"/> does.</summary>
internal sealed class SelfEntryOrAttackEventGame : TriggerEventGame
{
    private readonly SelfEntryEventGame _entry = new();
    private readonly SelfAttackEventGame _attack = new();

    internal override string Id => "self-entry-or-attack";

    internal override bool ItNamesSource => true;

    internal override string? CopyEntersAgain(string head) =>
        "CR 104.4b, 707.2: the copy's entry would trigger the entry half of its own ability.";

    internal override IReadOnlyList<string> Heads => ["Whenever this creature enters or attacks"];

    internal override int Halves => 2;

    internal override ZoneType StartsIn(int half) => half == 0 ? _entry.SourceStartsIn : _attack.SourceStartsIn;

    internal override Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        half == 0 ? _entry.Cause(game, you, source, head, watch) : _attack.Cause(game, you, source, head, watch);

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(0, game, you, source, head, watch);
}
