using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #5830 — the store of "doesn't untap during … next untap step" restrictions
/// (CR 502.3, 611.2b) and what the untap step asks of it. The cards are proved
/// in games in <c>NextUntapStepInAGameTests</c>.
/// </summary>
public sealed class NextUntapStepStoreTests : IDisposable
{
    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Rule800_4a_ARestrictionThatNamesAPlayerWhoLeftIsDropped()
    {
        var bears = Creature(Alice);
        var giant = Creature(Alice);
        UntapStepRestrictions.SkipNextUntapStepOf(bears, Carol);
        UntapStepRestrictions.SkipNextUntapStepOf(giant, Bob);

        UntapStepRestrictions.PlayerLeft(Carol);

        UntapStepRestrictions.ShouldSkipUntap(bears, Carol).Should().BeFalse();
        UntapStepRestrictions.ShouldSkipUntap(giant, Bob).Should().BeTrue();
    }

    [Fact]
    public void Rule502_4_ARestrictionMadeDuringAnUntapStepWaitsForTheNext()
    {
        var bears = Creature(Alice);
        var mark = UntapStepRestrictions.NextUntapMark;
        UntapStepRestrictions.SkipItsControllersNextUntapStep(bears);

        UntapStepRestrictions.UntapStepHappened(Alice, mark);

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeTrue("it was made after that step began");

        UntapStepRestrictions.UntapStepHappened(Alice, UntapStepRestrictions.NextUntapMark);

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeFalse();
    }

    [Fact]
    public void Rule502_3_OnlyItsOwnStepEndsARestriction()
    {
        var bears = Creature(Alice);
        UntapStepRestrictions.SkipItsControllersNextUntapStep(bears);

        UntapStepRestrictions.ShouldSkipUntap(bears, Bob).Should().BeFalse("it names its controller's step");
        UntapStepRestrictions.UntapStepHappened(Bob, UntapStepRestrictions.NextUntapMark);

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeTrue();
    }

    [Fact]
    public void Rule701_43b_TwoRestrictionsForTheSameStepEndTogether()
    {
        var bears = Creature(Alice);
        UntapStepRestrictions.SkipNextUntapStepOf(bears, Alice);
        UntapStepRestrictions.SkipNextUntapStepOf(bears, Alice);

        UntapStepRestrictions.UntapStepHappened(Alice, UntapStepRestrictions.NextUntapMark);

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeFalse();
    }

    [Fact]
    public void Rule400_7_ARestrictionDoesNotFollowACardToANewObject()
    {
        var bears = Creature(Alice);
        UntapStepRestrictions.SkipItsControllersNextUntapStep(bears);

        _game.Leave(bears, Majik.Core.Zones.ZoneType.Hand);

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeFalse();
    }

    /// <summary>The untap step's own work with 200 restrictions on 200 tapped
    /// permanents: what it asks of each, then the retiring scan.</summary>
    [Fact]
    [Trait("Category", "Benchmark")]
    public void TwoHundredRestrictionsOverTwoHundredPermanentsStayCheap()
    {
        var permanents = Enumerable.Range(0, 200).Select(_ => Creature(Alice)).ToList();
        foreach (var permanent in permanents) UntapStepRestrictions.SkipItsControllersNextUntapStep(permanent);
        var held = 0;

        Benchmark.Within(TimeSpan.FromMilliseconds(2), () =>
        {
            held = 0;
            var mark = UntapStepRestrictions.NextUntapMark;
            foreach (var permanent in permanents)
                if (UntapStepRestrictions.ShouldSkipUntap(permanent, Alice)) held++;
            // Another player's step retires none of them: the same work each run.
            UntapStepRestrictions.UntapStepHappened(Bob, mark);
        });

        held.Should().Be(200);
    }

    private Permanent Creature(Player player) => (Permanent)_game.Place(player, "Grizzly Bears");
}
