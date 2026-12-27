using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[instruction]. If [condition], [instruction] instead." (CR 608.2c, 608.2h): four lands are out, so "two or
/// more" follows the second instruction and "nine or more" the first. Only one of them ever happens.</summary>
internal sealed class InsteadIfInstructionGame : TriggerInstructionGame
{
    private const string Insect = "create a 1/1 green Insect creature token. If you control ";
    private const string CopyInstead = " or more lands, create a token that's a copy of this creature instead";
    private const string Lives = "you gain 2 life. If you control ";
    private const string MoreLives = " or more lands, you gain 5 life instead";

    internal override string Id => "instead-if";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.EndsWith(CopyInstead, StringComparison.Ordinal) ? at.CopyEntersAgain(head) : null;

    internal override IReadOnlyList<string> Words =>
    [
        Insect + "two" + CopyInstead, Insect + "nine" + CopyInstead, Lives + "two" + MoreLives, Lives + "nine" + MoreLives,
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        for (var i = 0; i < 4; i++) game.Place(you, "Forest");
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var instead = words.Contains(" two or more", StringComparison.Ordinal);
        if (words.StartsWith(Lives, StringComparison.Ordinal))
            return Life(game, seat => seat == you ? instead ? 5 : 2 : 0);

        var name = source.Name;
        Permanent[] Tokens() =>
            [.. game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken)];
        var before = Tokens().ToHashSet();
        return times =>
        {
            var made = Tokens().Where(token => !before.Contains(token)).ToArray();
            Assert.All(made, token => Assert.Same(you, token.Controller));
            if (instead)
            {
                // A copy has the ability, so it may make more at a later event.
                Assert.All(made, token => Assert.Equal(name, token.Name));
                Assert.True(made.Length >= times, $"{made.Length} copies for {times} triggers");
                if (times == 0) Assert.Empty(made);
            }
            else
            {
                Assert.Equal(times, made.Length);
                Assert.All(made, token => Assert.Equal("Insect Token", token.Name));
            }
        };
    }
}
