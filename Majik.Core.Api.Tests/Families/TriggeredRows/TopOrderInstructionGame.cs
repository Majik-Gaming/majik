using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TopOrderInstructionGame : TriggerInstructionGame
{
    internal const string Example = "look at the top three cards of your library, then put them back in any order";
    private readonly PerGame<TopOrderObserver> _looks = new();
    internal override string Id => "reorder-library-top";
    internal override IReadOnlyList<string> Words => [Example];
    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var look = new TopOrderObserver(game, you, words);
        _looks[game] = look;
        look.Stock();
        look.Queue(8);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => _looks[game].Watch();
}
