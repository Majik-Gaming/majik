using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BecomesTappedEventGame : TriggerEventGame
{
    internal const string Self = "Whenever this creature becomes tapped";
    internal const string AnotherCreature = "Whenever another creature you control becomes tapped";
    internal override string Id => "becomes-tapped";
    internal override bool ItNamesSource => true;
    internal override bool ItNamesSourceFor(string head) => head == Self;
    internal override IReadOnlyList<string> Heads => [Self];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = Creature(game, you);
        game.SetTurn(you);
        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(other, you));
            Assert.True(Fx.Tap(source, game.Players.Last(seat => seat != you)));
            Assert.False(Fx.Tap(source, you));
        }

        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
