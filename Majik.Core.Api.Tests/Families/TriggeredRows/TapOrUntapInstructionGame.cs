using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapOrUntapInstructionGame : TriggerInstructionGame
{
    private const int Spares = 4;
    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "tap-or-untap";
    internal override IReadOnlyList<string> Words =>
    [
        "you may tap or untap target permanent", "you may tap or untap target creature",
        "you may tap or untap another target permanent", "you may tap or untap another target creature",
    ];

    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = TapVictims.Arrange(game, you, head, TapWords(words), Spares, chooseFromLegalTargets: true);

    internal override void Decline(TestGame game, Player you)
    {
        for (var i = 0; i < Spares; i++)
            game.Script(you).QueueChoice(options => options.Where(option => Equals(option, "Do nothing")).ToArray());
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        for (var i = 0; i < Spares; i++)
            game.Script(you).QueueChoice(options => options.Where(option => Equals(option, "Tap")).ToArray());
        return times => TapWordsRead.Of(TapWords(words)).Check(_victims[game], times);
    }

    private static string TapWords(string words) => "tap " + words["you may tap or untap ".Length..];
}
