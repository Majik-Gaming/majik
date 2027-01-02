using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal abstract class MillHandSpellGame : BoardSpellGame
{
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords => Mutations(Words);

    internal static IEnumerable<string> Mutations(string words)
    {
        yield return words.Replace(" cards", " objects", StringComparison.Ordinal);
        yield return words.Replace("mill two", "mill one", StringComparison.Ordinal)
            .Replace("mill three", "mill two", StringComparison.Ordinal)
            .Replace("mill four", "mill three", StringComparison.Ordinal)
            .Replace("mill five", "mill four", StringComparison.Ordinal);
        yield return words.Replace("permanent", "creature", StringComparison.Ordinal);
        yield return words.Replace("creature card", "land card", StringComparison.Ordinal);
        yield return words.Replace("cards milled this way", "cards in your graveyard", StringComparison.Ordinal);
        yield return words.Replace("your graveyard", "exile", StringComparison.Ordinal);
        yield return words.Replace("gain 2 life", "gain 1 life", StringComparison.Ordinal)
            .Replace("gain 1 life", "gain no life", StringComparison.Ordinal);
        yield return words.Replace("into your hand", "into your library", StringComparison.Ordinal)
            .Replace("to your hand", "to your library", StringComparison.Ordinal);
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var mill = MillHandWitness.Count(words);
        var group = words.StartsWith("each player", StringComparison.Ordinal);
        var life = words.EndsWith("gain 2 life", StringComparison.Ordinal) ? 2
            : words.EndsWith("gain 1 life", StringComparison.Ordinal) ? 1 : 0;
        var results = new List<(Player Player, ICard[] Kept, int Life, ICard[] Remaining)>();
        foreach (var player in game.Players)
        {
            var resolves = casters.Count(caster => caster == player);
            var picks = new List<ICard>();
            for (var n = 0; n < resolves; n++)
            {
                // Insert a known block for each resolution (the fixtures cast at most once per seat).
                var witness = words.Contains("instant or sorcery", StringComparison.Ordinal) ? "Lightning Bolt"
                    : words.Contains("land card or Elf", StringComparison.Ordinal)
                        || words.Contains("permanent card", StringComparison.Ordinal) ? "Forest" : "Grizzly Bears";
                var eligible = game.Place(player, witness,
                    Row == "mill-then-take" ? ZoneType.Library : ZoneType.Graveyard);
                if (Row == "mill-then-take")
                {
                    player.Zones.Library.RemoveCard(eligible);
                    player.Zones.Library.InsertCardAt(0, eligible);
                }
                picks.Add(eligible);
                if (words.Contains("creature card and a land", StringComparison.Ordinal))
                    picks.Add(game.Place(player, "Forest", ZoneType.Graveyard));
                if (group)
                    picks.Add(game.Place(player, "Hill Giant", ZoneType.Graveyard));

                var answer = picks.ToArray();
                if (group)
                    game.Script(player).QueueChoice(options =>
                    {
                        Assert.All(answer, card => Assert.Contains(card, options));
                        return answer;
                    });
                else
                    foreach (var card in answer)
                    {
                        if (Row == "mill-then-return")
                            game.Script(player).QueueFromPile(offered =>
                            {
                                Assert.Contains(card, offered);
                                return card;
                            });
                        else
                            game.Script(player).QueueFromRevealed((shown, offered) =>
                            {
                                Assert.Contains(card, shown);
                                Assert.Contains(card, offered);
                                Assert.All(shown, c => Assert.Equal(ZoneType.Graveyard, c.Zone));
                                return card;
                            });
                    }
            }
            var moved = mill * (group ? casters.Count : resolves);
            results.Add((player, picks.ToArray(), player.LifeTotal + life * resolves,
                player.Zones.Library.CardsView.Skip(moved).ToArray()));
        }

        return new Board(() => string.Join("/", results.Select(row =>
            row.Kept.All(card => card.Zone == ZoneType.Hand)
            && row.Player.LifeTotal == row.Life
            && row.Remaining.SequenceEqual(row.Player.Zones.Library.CardsView))), string.Join("/", results.Select(_ => true)));
    }
}

internal sealed class MillThenTakeSpellGame : MillHandSpellGame
{
    internal override string Row => "mill-then-take";
    internal override string Words => "mill five cards. You may put a permanent card from among the cards milled this way into your hand";
}

internal sealed class MillThenReturnSpellGame : MillHandSpellGame
{
    internal override string Row => "mill-then-return";
    internal override string Words => "mill three cards, then you may return a creature card from your graveyard to your hand";
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class MillHandSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Take = "mill-then-take";
    private const string Return = "mill-then-return";

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Take)]
    public Task TakeBaseline() => Baseline(new MillThenTakeSpellGame());

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Return)]
    public Task ReturnBaseline() => Baseline(new MillThenReturnSpellGame());

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Take)]
    public Task TakeAtFourSeats() => Sweep(Take, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Return)]
    public Task ReturnAtFourSeats() => Sweep(Return, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Take)]
    public Task TakeWithAnotherController() => Sweep(Take, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Return)]
    public Task ReturnWithAnotherController() => Sweep(Return, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Take)]
    public Task TakeOnCopy() => Sweep(Take, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Return)]
    public Task ReturnOnCopy() => Sweep(Return, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Take)]
    public Task TakeAfterExile() => new MillThenTakeInAGameTests().WastefulHarvestFindsOnlyTheNewBatchInItsPublicDestination(4, true);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Return)]
    public Task ReturnAfterExile() => new MillThenTakeInAGameTests().CorpseChurnOffersOldCardsButOmitsRedirectedOnes(4, true);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Take)]
    public Task TakeAfterCounterAndRecast() => CounterAndRecast(Take);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Return)]
    public Task ReturnAfterCounterAndRecast() => CounterAndRecast(Return);

    private Task CounterAndRecast(string row) => new InstructionSpellProof().Sweep(row, Variant.Plain,
        ((BoardSpellGame)SpellRowGame.For(row)).CounteredThenCastAgain, output);

    private static Task Baseline(BoardSpellGame game) => ProofRunner.For(new InstructionSpellProof())
        .Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{game.Row};{game.Words}"));

    private Task Sweep(string row, Variant variant) => new InstructionSpellProof().Sweep(row, variant,
        (name, setting) => SpellRowGame.For(row).PlayCard(name, setting, variant == Variant.ThreeSeats ? 4 : 2), output);
}
