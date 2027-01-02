using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TapOrUntapThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Hyperion Blacksmith", 1, OpponentWordings.AnOpponent)]
    public async Task HyperionBlacksmithCanTapOrUntapEitherOpponentsArtifact()
    {
        foreach (var untap in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            var source = (Permanent)game.Place(you, "Hyperion Blacksmith");
            var mine = (Permanent)game.Place(you, "Sol Ring");
            var theirs = (Permanent)game.Place(game.Bob, "Sol Ring");
            var other = (Permanent)game.Place(game.Carol, "Sol Ring");
            var target = untap ? other : theirs;
            if (untap) target.Tap();
            source.ClearSummoningSickness();
            var change = untap ? "Untap" : "Tap";
            game.Script(you).QueueChoice(options => [Assert.Single(options, option => Equals(option, change))]);

            Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), target));
            var legal = Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates;
            Assert.Contains(theirs, legal);
            Assert.Contains(other, legal);
            Assert.DoesNotContain(mine, legal);
            await game.ResolveAsync();
            Assert.True(source.IsTapped);
            Assert.Equal(!untap, target.IsTapped);
        }
    }
}
