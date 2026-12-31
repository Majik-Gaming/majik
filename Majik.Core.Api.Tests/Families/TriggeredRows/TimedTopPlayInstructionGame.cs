using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TimedTopPlayInstructionGame : TriggerInstructionGame
{
    internal const string Example = "exile the top two cards of your library. Until the end of your next turn, you may play those cards";

    internal override string Id => "exile-top-choose-play";
    internal override IReadOnlyList<string> Words => [Example];
    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        LookAndTakeEffectGame.Stock(game, you, ["Forest", "Memnite"]);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        new TimedTopPlayObserver(game, you, words).Watch();
}
