using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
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
        var step = Step(Alice);
        UntapStepRestrictions.SkipItsControllersNextUntapStep(bears);

        UntapStepRestrictions.UntapStepHappened(step);

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeTrue("it was made after that step began");

        UntapStepRestrictions.UntapStepHappened(Step(Alice));

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeFalse();
    }

    [Fact]
    public void Rule502_3_OnlyItsOwnStepEndsARestriction()
    {
        var bears = Creature(Alice);
        UntapStepRestrictions.SkipItsControllersNextUntapStep(bears);

        UntapStepRestrictions.ShouldSkipUntap(bears, Bob).Should().BeFalse("it names its controller's step");
        UntapStepRestrictions.UntapStepHappened(Step(Bob));

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeTrue();
    }

    [Fact]
    public void Rule701_43b_TwoRestrictionsForTheSameStepEndTogether()
    {
        var bears = Creature(Alice);
        UntapStepRestrictions.SkipNextUntapStepOf(bears, Alice);
        UntapStepRestrictions.SkipNextUntapStepOf(bears, Alice);

        UntapStepRestrictions.UntapStepHappened(Step(Alice));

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

    [Fact]
    public void Rule611_2c_APlayersRestrictionCoversWhatTheyControlOfItsTypesWhenAsked()
    {
        UntapStepRestrictions.SkipNextUntapStepOf(Alice, CardType.Creature);
        var bears = Creature(Alice);
        var bobs = Creature(Bob);
        var island = (Permanent)_game.Place(Alice, "Island");

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeTrue("it arrived afterwards");
        UntapStepRestrictions.ShouldSkipUntap(bears, Bob).Should().BeFalse("it names Alice's step");
        UntapStepRestrictions.ShouldSkipUntap(bobs, Bob).Should().BeFalse("Alice doesn't control it");
        UntapStepRestrictions.ShouldSkipUntap(island, Alice).Should().BeFalse("not a creature");
    }

    [Fact]
    public void Rule502_4_APlayersRestrictionEndsOnlyWithTheirStepBegunAfterIt()
    {
        var bears = Creature(Alice);
        var step = Step(Alice);
        UntapStepRestrictions.SkipNextUntapStepOf(Alice, CardType.Creature, CardType.Land);

        UntapStepRestrictions.UntapStepHappened(step);
        UntapStepRestrictions.UntapStepHappened(Step(Bob));

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeTrue();

        UntapStepRestrictions.UntapStepHappened(Step(Alice));

        UntapStepRestrictions.ShouldSkipUntap(bears, Alice).Should().BeFalse();
    }

    [Fact]
    public void Rule800_4a_APlayersRestrictionIsDroppedWhenTheyLeave()
    {
        var bears = Creature(Carol);
        UntapStepRestrictions.SkipNextUntapStepOf(Carol, CardType.Creature);

        UntapStepRestrictions.PlayerLeft(Carol);

        UntapStepRestrictions.ShouldSkipUntap(bears, Carol).Should().BeFalse();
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
            var step = Step(Alice);
            foreach (var permanent in permanents)
                if (step.ShouldSkipUntap(permanent)) held++;
            // Another player's step retires none of them: the same work each run.
            UntapStepRestrictions.UntapStepHappened(Step(Bob));
        });

        held.Should().Be(200);
    }

    [Fact]
    public void AnExtraUntapUsesOnlyRestrictionsAlreadyInForceForThatStep()
    {
        var bears = Creature(Bob);
        bears.Tap();
        UntapStepRestrictions.MarkUntapsDuringOtherUntapSteps(bears, bears);
        UntapStepRestrictions.SkipItsControllersNextUntapStep(bears);
        var mark = UntapStepRestrictions.NextUntapMark;
        UntapStepRestrictions.SkipNextUntapStepOf(bears, Alice);

        var first = UntapStepRestrictions.DetermineUntapStep(Alice, mark);
        Assert.Same(bears, Assert.Single(first.ExtraUntaps()));
        UntapStepRestrictions.UntapStepHappened(first);
        var second = Step(Alice);
        Assert.Empty(second.ExtraUntaps());
        UntapStepRestrictions.UntapStepHappened(second);
        Assert.True(Step(Bob).ShouldSkipUntap(bears));
        Assert.Same(bears, Assert.Single(Step(Alice).ExtraUntaps()));
    }

    [Fact]
    public void DeterminingAnUnrestrictedUntapStepDoesNotAllocatePerPermanent()
    {
        var permanents = Enumerable.Range(0, 100).Select(_ => Creature(Alice)).ToArray();

        int CountHeld()
        {
            var held = 0;
            var step = Step(Alice);
            foreach (var permanent in permanents)
                if (step.ShouldSkipUntap(permanent)) held++;
            UntapStepRestrictions.UntapStepHappened(step);
            return held;
        }

        CountHeld();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var count = CountHeld();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, count);
        Assert.Equal(0, bytes);
    }

    private static UntapStepRestrictions.UntapStep Step(Player player) =>
        UntapStepRestrictions.DetermineUntapStep(player, UntapStepRestrictions.NextUntapMark);

    private Permanent Creature(Player player) => (Permanent)_game.Place(player, "Grizzly Bears");
}
