using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Project 352971238: the argument that a proved event and a proved instruction may be combined (line-shape proof design
/// 4.8a), played. Every pair of the product is a game: the event rows say what happens and how often the ability triggers,
/// the instruction rows what one trigger changes.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TriggerProductInAGameTests
{
    public static TheoryData<string, string, string, string> Pairs()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var on in TriggerEventGame.All)
        foreach (var head in on.Heads)
        foreach (var then in TriggerInstructionGame.All)
        foreach (var words in then.Words)
            data.Add(on.Id, head, then.Id, words);
        return data;
    }

    [Fact]
    public void EveryRowHasAGameOfItsSide()
    {
        Assert.Equal(TriggerProduct.Events.Select(row => row.Id), TriggerEventGame.All.Select(game => game.Id));
        Assert.Equal(TriggerProduct.Instructions.Select(row => row.Id), TriggerInstructionGame.All.Select(game => game.Id));
    }

    // Each head is its row's shape, and each words its row's: a game of another shape proves nothing of the row.
    [Theory]
    [MemberData(nameof(Pairs))]
    public void ThePairIsInTheProductAndClaimed(string on, string head, string then, string words)
    {
        var frame = TriggerProductGame.Frame(head, words);

        Assert.Equal(on, TriggerProduct.EventOf(frame.When)?.Id);
        Assert.Equal(then, TriggerProduct.InstructionOf(frame.Effect)?.Id);
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task EachEventMakesTheInstructionHappenOnce(string on, string head, string then, string words)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            await Play(game, game.Alice, game.Alice, on, head, then, words);
        }
    }

    // CR 108.3, 109.5: the source is Alice's card, Bob controls it; "you" is Bob for every event and instruction.
    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task TheControllerOfAStolenSourceGetsTheInstruction(string on, string head, string then, string words)
    {
        using var game = Seats(4);
        await Play(game, game.Alice, game.Bob, on, head, then, words);
    }

    private sealed class NeedsAPlayer : TriggerInstructionRow
    {
        internal override string Id => "needs-a-player";
        internal override TriggerOffer Needs => TriggerOffer.Source | TriggerOffer.Player;
        internal override bool Records(EffectDef effect) => false;
        internal override bool Matches(EffectDef effect) => false;
    }

    private sealed class OffersTheObject : TriggerEventRow
    {
        internal override string Id => "offers-the-object";
        internal override TriggerOffer Offers => TriggerOffer.Source | TriggerOffer.Object;
        internal override bool Matches(TriggerDef trigger) => false;
    }

    // CR 603.2: an instruction that reads "that player" has nothing to read after an event that names none.
    [Fact]
    public void APairIsAllowedOnlyWhenTheEventOffersAllTheInstructionNeeds()
    {
        Assert.False(TriggerProduct.Allows(new OffersTheObject(), new NeedsAPlayer()));
        Assert.All(TriggerProduct.Events.SelectMany(on => TriggerProduct.Instructions.Select(then => (on, then))),
            pair => Assert.True(TriggerProduct.Allows(pair.on, pair.then)));
    }

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
            : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static Task Play(TestGame game, Majik.Core.Players.Player owner, Majik.Core.Players.Player you, string on, string head,
        string then, string words) =>
        TriggerProductGame.Play(game, owner, you, TriggerEventGame.All.Single(row => row.Id == on), head,
            TriggerInstructionGame.All.Single(row => row.Id == then), words);
}
