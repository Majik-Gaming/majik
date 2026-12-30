using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControllerLifeChangedConditionGame : TriggerConditionGame
{
    internal const string Gain = "you gained life this turn";
    internal const string Loss = "you lost life this turn";
    internal override string Id => "controller-life-changed";
    internal override IReadOnlyList<string> Texts => [Gain, Loss];
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var player = met ? you : game.Players.First(player => game.Game.AreOpponents(you.Id, player.Id));
        if (text == Gain) player.GainLife(1);
        else player.LoseLife(1);
    }
}
