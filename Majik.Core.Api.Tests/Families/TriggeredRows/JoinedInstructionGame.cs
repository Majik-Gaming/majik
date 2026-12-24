using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Two instructions of one sentence or two, done in printed order (CR 608.2c): draws, life gained and lost, and one
/// step with a target before or after them.
/// The numbers are written out beside each wording and read by nothing of the engine.</summary>
internal sealed class JoinedInstructionGame : TriggerInstructionGame
{
    private static readonly Dictionary<string, (int Draws, int Yours, int Theirs)> Wordings = new(StringComparer.Ordinal)
    {
        ["you draw a card and you lose 1 life"] = (1, -1, 0),
        ["you draw a card and lose 1 life"] = (1, -1, 0),
        ["draw two cards, then you lose 2 life"] = (2, -2, 0),
        ["you lose 1 life and draw a card"] = (1, -1, 0),
        ["you gain 1 life and draw a card"] = (1, 1, 0),
        ["each opponent loses 1 life and you draw a card"] = (1, 0, -1),
        ["draw a card. You gain 2 life"] = (1, 2, 0),
        ["you gain 2 life, and each opponent loses 2 life"] = (0, 2, -2),
        ["each opponent loses 1 life and you gain 1 life"] = (0, 1, -1),
        ["destroy target artifact and you gain 2 life"] = (0, 2, 0),
        ["destroy up to one target creature. You gain 1 life"] = (0, 1, 0),
        ["draw a card, then destroy another target artifact"] = (1, 0, 0),
        ["create a 1/1 red Elemental creature token and you gain 1 life"] = (0, 1, 0),
    };

    private readonly Dictionary<TestGame, Permanent[]> _victims = [];

    internal override string Id => "joined";

    internal override IReadOnlyList<string> Words => [.. Wordings.Keys];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = words.Contains("destroy ", StringComparison.Ordinal)
            ? DestroyTargetInstructionGame.Victims(game, you, head, words) : [];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (draws, yours, theirs) = Wordings[words];
        var hands = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var lives = Life(game, seat => seat == you ? yours : theirs);
        return times =>
        {
            foreach (var (seat, hand) in hands) Assert.Equal(hand + (seat == you ? times * draws : 0), seat.Zones.Hand.GetCards().Count());
            lives(times);
            DestroyTargetInstructionGame.Destroyed(_victims[game], _victims[game].Length == 0 ? 0 : times);
        };
    }
}
