using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OpponentLostLifeConditionGame : TriggerConditionGame
{
    internal const string Text = "an opponent lost life this turn";
    internal override string Id => "opponent-lost-life";
    internal override IReadOnlyList<string> Texts => [Text];

    // The life loss stays in the record while that opponent is in the game. The departure case has its own game.
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var loser = met ? game.Players.Last(p => game.Game.AreOpponents(you.Id, p.Id)) : you;
        loser.LoseLife(1);
    }
}
