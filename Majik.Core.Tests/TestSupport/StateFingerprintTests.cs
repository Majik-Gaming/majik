using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.TestSupport;

public sealed class StateFingerprintTests
{
    private static string WithoutIds(string text) => Regex.Replace(text, "#[0-9a-f]{6}", "");

    // #6042. Reverse which physical card has the lower ID without changing the board.
    private static string Bears(bool reverse, bool token, bool tapSecond = false)
    {
        using var game = new TestGame();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7));
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        if (reverse) (first, second) = (second, first);
        if (token) second.MarkAsToken();
        (tapSecond ? second : first).Tap();
        return StateFingerprint.Of(game.Players, null, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EquivalentBoardsKeepTheSameOrderAcrossIdChanges(bool token)
    {
        var forward = Bears(false, token);
        var reverse = Bears(true, token);
        forward.Should().NotBe(reverse, "undo must still distinguish which physical card was tapped");
        WithoutIds(forward).Should().Be(WithoutIds(reverse));
    }

    [Fact]
    public void TappingTheTokenInsteadOfItsSourceStillDiffersAcrossReplays() =>
        WithoutIds(Bears(false, true)).Should().NotBe(WithoutIds(Bears(false, true, tapSecond: true)));

    [Fact]
    public void TheLibraryKeepsItsOrder()
    {
        static string Library(string top, string bottom)
        {
            using var game = new TestGame();
            game.Place(game.Alice, top, ZoneType.Library);
            game.Place(game.Alice, bottom, ZoneType.Library);
            return WithoutIds(StateFingerprint.Of(game.Players, null, 0));
        }

        Library("Island", "Forest").Should().NotBe(Library("Forest", "Island"));
    }
}
