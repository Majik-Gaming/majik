using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BecomesTappedEventGame : TriggerEventGame
{
    internal const string Self = "Whenever this creature becomes tapped";
    internal const string UntappedSelf = "Whenever this creature becomes untapped";
    internal const string UntappedPermanent = "Whenever a permanent becomes untapped";
    internal const string UntappedYours = "Whenever a permanent you control becomes untapped";
    internal const string AnotherCreature = "Whenever another creature you control becomes tapped";
    internal override string Id => "becomes-tapped";
    internal override bool ItNamesSource => true;
    internal override bool ItNamesSourceFor(string head) => head is Self or UntappedSelf;
    internal override IReadOnlyList<string> Heads => [Self, UntappedSelf];

    internal override bool PlaysPrintedHead(string head) =>
        head is UntappedPermanent or UntappedYours || base.PlaysPrintedHead(head);

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = Creature(game, you);
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        using (game.Game.EnterScope())
        {
            if (head is UntappedPermanent or UntappedYours)
            {
                // Each permanent's untap is one event, "you control" only of yours; the source stays untapped here.
                var theirs = Creature(game, foe);
                var untapped = head == UntappedYours ? other : theirs;
                if (head == UntappedYours)
                {
                    Assert.True(Fx.Tap(theirs, foe));
                    Assert.True(Fx.Untap(theirs));
                    // Counted here, or a trigger on theirs would pass for the one on yours.
                    Assert.Equal(0, game.Services.Triggers.PendingCount);
                }

                Assert.False(Fx.Untap(untapped));
                Assert.True(Fx.Tap(untapped, foe));
                Assert.True(Fx.Untap(untapped));
                Assert.False(Fx.Untap(untapped));
            }
            else if (head == UntappedSelf)
            {
                // CR 603.2e: neither an untap of an untapped permanent nor another permanent's is the event.
                Assert.False(Fx.Untap(source));
                Assert.True(Fx.Tap(other, you));
                Assert.True(Fx.Untap(other));
                Assert.True(Fx.Tap(source, foe));
                Assert.True(Fx.Untap(source));
                Assert.False(Fx.Untap(source));
            }
            else
            {
                Assert.True(Fx.Tap(other, you));
                Assert.True(Fx.Tap(source, foe));
                Assert.False(Fx.Tap(source, you));
            }
        }

        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
