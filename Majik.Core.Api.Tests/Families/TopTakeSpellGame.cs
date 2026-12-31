using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TopTakeSpellGame : BoardSpellGame
{
    internal const string Key = "look-and-take";
    internal override string Row => Key;
    internal override string Words => "look at the top three cards of your library. You may reveal a creature or land "
        + "card from among them and put it into your hand. Put the rest on the bottom of your library in any order";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords => [Words + ", then shuffle", Words.Replace(" or ", " and/or ", StringComparison.Ordinal)];

    private protected override Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardEntity card, string words)
    {
        var first = PrintedLines.Of(card)[1].Text;
        if (first == "Put two +1/+1 counters on target creature.")
        {
            var target = (Permanent)game.Place(foe, "Grizzly Bears");
            var board = Arrange(game, casters, foe, words);
            return board with
            {
                Chosen = [target],
                Observe = () => target.Counters.Count(CounterType.PlusOnePlusOne).ToString(),
                Expected = (2 * casters.Count).ToString(),
            };
        }

        if (first.EndsWith(" deals 3 damage to any target.", StringComparison.Ordinal))
        {
            var before = foe.LifeTotal;
            var board = Arrange(game, casters, foe, words);
            return board with
            {
                Chosen = [foe],
                Observe = () => foe.LifeTotal.ToString(),
                Expected = (before - 3 * casters.Count).ToString(),
            };
        }

        // The discard row sets the target. A copy that keeps its own controller as that opponent
        // does nothing, including the look (CR 608.2b, 707.10c).
        if (first == "Target opponent discards a card.")
            return Arrange(game, casters.Where(caster => caster != foe).ToArray(), foe, words);

        return Arrange(game, casters, foe, words);
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var decline = words.EndsWith("If you didn't put a card into your hand this way, draw a card", StringComparison.Ordinal);
        var observers = casters.Select(caster => new TopTakeObserver(game, caster, words, decline)).ToArray();
        foreach (var observer in observers) observer.Queue();
        return new(() => "look checked", "look checked")
        {
            Then = () =>
            {
                foreach (var observer in observers) observer.Check();
                return Task.CompletedTask;
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class TopTakeSpellProofTests(ITestOutputHelper output)
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Proof = "line." + Family;
    private const string Row = TopTakeSpellGame.Key;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Proof, Scenario.Baseline, Partition = Row)]
    public Task ASpellUsesThePrintedPrefixAndKind() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(Family, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task LooksAtTheControllersLibrary() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task LooksWithThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task LooksFromASpellCopy() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredSpellDoesNotLook() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Proof, Scenario.Replacement, Partition = Row)]
    public Task PublicRemainderGoesThroughReplacements() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}
