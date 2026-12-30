using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"tap target ..." (CR 701.26, 603.3d, 608.2b).</summary>
internal sealed class TapTargetInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "tap-target";

    internal override IReadOnlyList<string> Words =>
    [
        "tap target creature", "tap target creature an opponent controls", "tap up to one target creature", "tap target creature or land",
        "you may tap target creature", "tap two target creatures", "tap up to two target creatures",
    ];

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = TapVictims.Arrange(game, you, head, words, Spares, chooseFromLegalTargets: at is SelfBecomesTargetEventGame);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var read = TapWordsRead.Of(words);
        return times => read.Check(victims, times * read.Count);
    }
}
