using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControllerLifeChangedConditionGame : TriggerConditionGame
{
    internal const string Gain = "you gained life this turn";
    internal const string Loss = "you lost life this turn";
    internal const string GainThree = "you gained 3 or more life this turn";
    internal override string Id => "controller-life-changed";
    internal override IReadOnlyList<string> Texts => [Gain, Loss, GainThree];
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var player = met ? you : game.Players.First(player => game.Game.AreOpponents(you.Id, player.Id));
        if (text == GainThree)
        {
            // CR 119.3: gains add up over the turn, whatever was lost between them. Two of yours and three of an
            // opponent's are too few.
            var foe = game.Players.First(seat => game.Game.AreOpponents(you.Id, seat.Id));
            you.GainLife(2);
            if (!met)
            {
                foe.GainLife(3);
                return;
            }
            you.LoseLife(3);
            you.GainLife(1);
        }
        else if (text == Gain) player.GainLife(1);
        else player.LoseLife(1);
    }
}
