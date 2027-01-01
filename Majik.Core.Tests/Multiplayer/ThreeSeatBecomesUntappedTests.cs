using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"Whenever this creature becomes untapped, target creature an opponent controls ..." at three seats (CR 102.2,
/// 603.2e, 701.26b): the third seat's creature may be chosen and is the only one changed.</summary>
public class ThreeSeatBecomesUntappedTests
{
    [Fact]
    [ThreeSeatProof("Deepwater Hypnotist", 1, OpponentWordings.AnOpponent)]
    public async Task TheUntapTriggerWeakensTheThirdSeatsCreatureAlone()
    {
        using var game = new TestGame(carol: new());
        var (you, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, "Deepwater Hypnotist");
        var mine = (Creature)game.Place(you, "Grizzly Bears");
        var theirs = (Creature)game.Place(bob, "Grizzly Bears");
        var chosen = (Creature)game.Place(carol, "Grizzly Bears");
        game.Script(you).QueueTargets([chosen]);

        using (game.Game.EnterScope())
        {
            Fx.Tap(source, you).Should().BeTrue();
            Fx.Untap(source).Should().BeTrue();
        }

        await game.ResolveAsync();

        game.Script(you).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().Contain([theirs, chosen]).And.NotContain(mine);
        (chosen.Power, theirs.Power, mine.Power).Should().Be((-1, 2, 2));
    }
}
