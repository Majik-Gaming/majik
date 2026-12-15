using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public class GrantedConvokeInAGameCopyTests
{
    /// <summary>CR 611.3a, 702.51a: the bot's search plays the grant in its own copy, and tapping
    /// there taps nothing in the game it came from.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGameHasTheGrantOfItsOwnChiefEngineer(bool nested)
    {
        using var live = new TestGame();
        var chief = (Permanent)live.Enter(live.Alice, "Chief Engineer");
        var spell = live.Place(live.Alice, "Bonesplitter", ZoneType.Hand);
        using var copy = new GameCopy(live);
        using var fork = nested ? copy.Fork() : null;
        var game = fork ?? copy;
        var (copiedChief, copiedSpell) = nested
            ? (fork!.Of(copy.Of(chief)), fork.Of(copy.Of(spell)))
            : (copy.Of(chief), copy.Of(spell));
        var seat = nested ? copy.Of(live.Alice) : live.Alice;
        game.Script(seat).QueueChoice(options => options);

        (await game.ActAsync(seat, new PriorityAction.CastSpell(copiedSpell, []))).Should().BeTrue();

        (copiedChief.IsTapped, chief.IsTapped).Should().Be((true, false));
        spell.Zone.Should().Be(ZoneType.Hand);
    }
}
