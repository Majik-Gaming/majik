using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the "where X is" row, on every event of the product. Each seat has its own number of Gates, which
/// no event makes or destroys, so X is the same at each resolution, and a count of every player's, or of another player's,
/// shows (CR 109.5). The opponents attacked this turn are the whole-card games'.</summary>
internal sealed class WhereXInstructionGame : TriggerInstructionGame
{
    private const string Gates = ", where X is the number of Gates you control";
    internal const string DrawThenLand = "draw X cards, then you may put up to X land cards from your hand onto the battlefield tapped";
    internal const string AttachedCount = DrawThenLand + ", where X is the number of other creatures you control with a Communicator attached to them";

    // Cards drawn, your life and each opponent's, per one of X.
    private static readonly Dictionary<string, (int Draws, int Yours, int Theirs)> Wordings = new(StringComparer.Ordinal)
    {
        ["you draw X cards and you lose X life" + Gates] = (1, -1, 0),
        ["you draw X cards and lose X life" + Gates] = (1, -1, 0),
        ["you gain X life and draw X cards" + Gates] = (1, 1, 0),
        ["each opponent loses X life and you gain X life" + Gates] = (0, 1, -1),
        [AttachedCount] = (1, 0, 0),
    };

    internal override string Id => "where-x";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => words == AttachedCount
        ? at is SelfAttackEventGame ? null : "The draw and land entry pair is played on the source's attack."
        : at is PlayerDrawsEventGame && Wordings[words].Draws > 0 ? PlayerDrawsEventGame.DrawAgain(head) : null;

    internal override IReadOnlyList<string> Words => [.. Wordings.Keys];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == AttachedCount)
        {
            var other = (Permanent)game.Place(you, "Goblin Piker");
            CountedDrawThenHandEntryInAGameTests.Attach(game, game.Players.Last(seat => seat != you), other);
            DrawThenHandEntryEffectGame.ArrangeLands(game, you);
        }

        var seats = game.Players.ToList();
        foreach (var seat in seats)
        {
            for (var i = 0; i <= seats.IndexOf(seat); i++)
                game.Place(seat, (Card)DefinitionBuild.Build(
                    CardDefinition.Land("Fixture Gate").WithSubtype(CardSubtype.Gate).Build(), seat));
            for (var i = 0; i < 24; i++) game.Place(seat, "Island", ZoneType.Library);
        }
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (draws, yours, theirs) = Wordings[words];
        var x = words == AttachedCount ? 1 : game.Players.ToList().IndexOf(you) + 1;
        var library = you.Zones.Library.Count;
        var lands = you.Zones.Hand.CardsView.OfType<Permanent>().ToArray();
        var hands = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var lives = Life(game, seat => x * (seat == you ? yours : theirs));
        return times =>
        {
            foreach (var (seat, hand) in hands)
                Assert.Equal(hand + (seat == you && words != AttachedCount ? times * x * draws : 0),
                    seat.Zones.Hand.GetCards().Count());
            if (words == AttachedCount)
            {
                Assert.Equal(library - times, you.Zones.Library.Count);
                Assert.Equal(times, lands.Count(land => land.IsPresentOnBattlefield && land.IsTapped));
            }
            lives(times);
        };
    }
}
