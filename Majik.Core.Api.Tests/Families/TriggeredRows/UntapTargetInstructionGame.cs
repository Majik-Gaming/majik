using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"untap target ..." (CR 701.26, 603.3d, 608.2b).</summary>
internal sealed class UntapTargetInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "untap-target";

    internal override IReadOnlyList<string> Words =>
    [
        "untap target creature", "untap another target permanent", "untap up to one other target creature", "untap target land",
        "you may untap target creature", "untap two target creatures", "untap up to two target creatures",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = TapVictims.Arrange(game, you, head, words, Spares, chooseFromLegalTargets: true);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var read = TapWordsRead.Of(words);
        // An untap step may have passed since they were put out.
        foreach (var victim in victims.Where(victim => !victim.IsTapped)) victim.Tap();
        return times => read.Check(victims, times * read.Count);
    }
}
