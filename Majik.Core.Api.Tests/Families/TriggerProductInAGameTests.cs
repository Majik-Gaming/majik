using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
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
    // The events of the source itself, after which "it" is the source (CR 603.2).
    private static readonly string[] SelfEvents =
        ["self-entry", "self-death", "self-attack", "self-combat-damage", "self-entry-or-attack", "self-entry-or-death", "self-cycles"];

    public static TheoryData<string, string, string, string> Pairs()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var on in TriggerEventGame.All)
        foreach (var then in TriggerInstructionGame.All)
        foreach (var words in then.Words)
        foreach (var head in then.Hosted(words) ? on.HostedHeads : on.Heads)
            // A copy the product refuses may have no frame at all: a departure, and "you may" after an entry, have no other reader.
            if (!(then.Id == "token-copy" && TriggerProductGame.TryFrame(head, words) is null)
                && TriggerProductGame.Allowed(head, words)) data.Add(on.Id, head, then.Id, words);
        return data;
    }

    // A pair left out of the games is one the product refuses: a source that died is no permanent to change (CR 400.7),
    // "that player" and "defending player" need an event that names one (CR 603.2, 508.5), and a token that could be the
    // next entry the head watches would trigger it again without end (CR 104.4b).
    [Fact]
    public void OnlyWhatTheEventCannotGiveIsLeftOut()
    {
        string[] changesTheSource = ["return-self", "source-counters", "source-keywords", "source-pump", "source-pump-and-keywords", "reveal-top-counters"];
        var left = (from at in TriggerEventGame.All
                    from then in TriggerInstructionGame.All
                    from words in then.Words
                    from head in then.Hosted(words) ? at.HostedHeads : at.Heads
                    where then.Id != "token-copy" && !TriggerProductGame.Allowed(head, words)
                    select (On: at.Id, Then: then.Id, Head: head, Words: words)).ToList();

        // Only these events keep the source out of instructions that change it. "It" is read after the source's own event.
        string[] noChangeableSource = ["attached-attack", "enchanted-player-attacked", "self-death", "self-entry-or-death", "self-cycles"];
        Assert.All(left, pair => Assert.True(
            pair.On == "attached-combat-damage"
            || pair.Then == "attacked-player-rewards" && pair.On != "enchanted-player-attacked"
            || pair.Then == "copy-triggering-cast-or-draw" && pair.On != "your-cast"
            || pair.Words == ExileCreatedTokensEffectGame.VariableWords && pair.On != "your-cast"
            || pair.Then == "conditional-goad-pair" && pair.Head != "When this creature enters"
            || pair.Then == "produced-mana-stays" && pair.On != "self-attack"
            || noChangeableSource.Contains(pair.On) && (changesTheSource.Contains(pair.Then) || pair.Then == "attack-look-cast")
            || noChangeableSource.Contains(pair.On) && pair.Then is "restrict-combat" or "joined"
                && pair.Words.Contains("this creature", StringComparison.Ordinal)
            || noChangeableSource.Contains(pair.On) && pair.Then == "hold-untap" && pair.Words.StartsWith("it ", StringComparison.Ordinal)
            || pair.Then is "restrict-combat" or "hold-untap"
                && pair.Words.StartsWith("that creature", StringComparison.Ordinal) && pair.On != "entry"
            // "That player" is one the event names (CR 603.2): your own draw names nobody.
            || (pair.Words.StartsWith("that player loses", StringComparison.Ordinal)
                || pair.Words.StartsWith("they lose", StringComparison.Ordinal)) && pair.On != "self-combat-damage"
            // CR 104.4b: each player's draw is your next one, and each opponent's is an opponent's next one.
            || pair.On == "player-draws" && pair.Then == "players-draw"
            // The separate cast-entry game includes the required intervening condition.
            || pair.Then == "counter-then-cast"
            || pair.Words.StartsWith("it ", StringComparison.Ordinal) && !SelfEvents.Contains(pair.On)
            // CR 109.5, 608.2c: "you" is the controller. This head only introduces the creature as a new referent.
            || pair.Head == WatchedCombatDamageEventGame.HitsYou
                && (pair.Words.StartsWith("that player loses", StringComparison.Ordinal)
                    || pair.Words.StartsWith("they lose", StringComparison.Ordinal)
                    || pair.Words.EndsWith("that player", StringComparison.Ordinal))
            || pair.Then == "destroy-that-creature" && pair.Head != WatchedCombatDamageEventGame.HitsYou
            // "that creature" needs an event about one other permanent.
            || pair.Then == "turn-change-that" && pair.On != "entry"
            || pair.Then == "copy-cast" && pair.On != "your-cast"
            || pair.Then == "lesser-shared-type-cast" && (pair.On != "your-cast"
                || pair.Head.EndsWith("spell with one or more targets", StringComparison.Ordinal))
            || pair.Words.EndsWith("that player", StringComparison.Ordinal) && pair.On != "self-combat-damage"
            // CR 121.2: each draw of yours would be the next event.
            || pair.On == "player-draws" && pair.Then is "draw" or "joined" or "counted" or "where-x" or "may-pay" && pair.Words.Contains("draw", StringComparison.OrdinalIgnoreCase)
            || pair.On == "player-draws" && pair.Then == "reveal-top-counters"
            || (pair.Then == "draw" && pair.Words.EndsWith("that many cards", StringComparison.Ordinal)
                || pair.Then is "creature-tokens" or "predefined-tokens"
                    && pair.Words.StartsWith("create that many ", StringComparison.Ordinal))
                && pair.On != "self-combat-damage"
                && !pair.Head.StartsWith("Whenever a creature you control deals combat damage to ", StringComparison.Ordinal)
                && !pair.Head.StartsWith("Whenever a Saproling you control deals combat damage to ", StringComparison.Ordinal)
            || pair.Words.EndsWith("defending player", StringComparison.Ordinal) && pair.On != "self-attack"
            || pair.Words.EndsWith("the player or planeswalker it's attacking", StringComparison.Ordinal) && pair.On != "self-attack"
            || pair.Then == CountedAttackPumpRow.Name && pair.On != "self-attack"
            || pair.On == "entry" && pair.Words.Contains(" creature token", StringComparison.Ordinal)
            // A copy of the source would be its own next entry (CR 104.4b).
            || pair.Then == "instead-if" && pair.Words.Contains("copy of this creature", StringComparison.Ordinal)
               && pair.On.StartsWith("self-entry", StringComparison.Ordinal),
            $"{pair.On}: {pair.Words}"));
        Assert.Equal(
            TriggerEventGame.All.Where(on => noChangeableSource.Contains(on.Id)).Sum(on => on.Heads.Count)
                * TriggerInstructionGame.All.Where(then => changesTheSource.Contains(then.Id))
                .Sum(then => then.Words.Count),
            left.Count(pair => changesTheSource.Contains(pair.Then) && noChangeableSource.Contains(pair.On)));
        Assert.DoesNotContain(left, pair => pair.On == "attached-attack"
            && pair.Words.EndsWith("defending player", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("this creature deals 1 damage to that player")]
    [InlineData("that player loses 1 life and you gain 2 life")]
    [InlineData("that player loses 1 life")]
    [InlineData("they lose 2 life")]
    public void WatchedCombatDamageToYouIntroducesOnlyTheCreature(string words)
    {
        var head = WatchedCombatDamageEventGame.HitsYou;
        Assert.False(TriggerProductGame.Allowed(head, words));
        if (TriggerProductGame.TryFrame(head, words) is { } syntax)
            Assert.Null(TriggeredLineFamily.ProofOf(syntax));
    }

    // CR 303.4f: only an Aura has a host as it enters, so no other event of a creature offers one.
    [Theory]
    [InlineData("When this creature enters", "tap enchanted creature", false)]
    [InlineData("Whenever this creature attacks", "tap enchanted creature", false)]
    [InlineData("When this Aura enters", "tap enchanted creature", true)]
    [InlineData("When this Aura enters", "tap enchanted permanent", true)]
    [InlineData("When this creature enters", "tap enchanted creature and you become the monarch", false)]
    public void TheHostNeedsAnAurasOwnEntry(string head, string words, bool allowed) =>
        Assert.Equal(allowed, TriggerProductGame.TryFrame(head, words) is { } frame && TriggerProductGame.Allowed(frame));

    // CR 104.4b: no copy where the new token would be an event of the head again; a self event names no "that creature".
    [Theory]
    [InlineData("When this creature enters", "create a token that's a copy of this creature", false)]
    [InlineData("Whenever another creature you control enters", "create a token that's a copy of that creature", false)]
    [InlineData("Whenever another nontoken creature you control enters", "create a token that's a copy of that creature", true)]
    [InlineData("Whenever this creature attacks", "create a token that's a copy of this creature", true)]
    [InlineData("Whenever this creature attacks", "create a token that's a copy of that creature", false)]
    public void ACopyNeedsAnEventItsTokenCannotMakeAgain(string head, string words, bool allowed) =>
        Assert.Equal(allowed, TriggerProductGame.Allowed(TriggerProductGame.Frame(head, words)));

    // CR 104.4b, 603.2: a creature token would be a new entry of the head. "Nontoken" sees none.
    [Theory]
    [InlineData("Whenever another creature you control enters", "create a 1/1 red Elemental creature token", false)]
    [InlineData("Whenever a creature an opponent controls enters", "create a 1/1 red Elemental creature token", false)]
    [InlineData("Whenever an artifact you control enters", "create a 1/1 colorless Soldier artifact creature token", false)]
    [InlineData("Whenever one or more creatures you control enter", "create a 1/1 red Elemental creature token", false)]
    [InlineData("Whenever another creature you control enters", "you gain 1 life and create a 1/1 red Elemental creature token", false)]
    [InlineData("Whenever another nontoken creature you control enters", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever you cast a noncreature spell", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever you cast or copy an instant or sorcery spell", "create a 1/1 red Elemental creature token", true)]
    [InlineData("When this creature enters", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever you attack", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever one or more creatures attack", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever this creature enters or attacks", "create a 1/1 red Elemental creature token", true)]
    [InlineData("When this creature enters or dies", "create a 1/1 red Elemental creature token", true)]
    public void ATokenNeedsAnEventItCannotMakeAgain(string head, string words, bool allowed) =>
        Assert.Equal(allowed, TriggerProductGame.TryFrame(head, words) is { } frame && TriggerProductGame.Allowed(frame));

    [Fact]
    public void EveryRowHasAGameOfItsSide()
    {
        Assert.Equal(TriggerProduct.Events.Select(row => row.Id), TriggerEventGame.All.Select(game => game.Id));
        Assert.Equal(TriggerProduct.Instructions.Select(row => row.Id), TriggerInstructionGame.All.Select(game => game.Id));
    }

    // These pairs exercise the attachment's controller and the event amount with each predefined token reading.
    [Theory]
    [InlineData(AttachedCombatDamageEventGame.Equipped, "create that many Treasure tokens")]
    [InlineData(AttachedCombatDamageEventGame.Equipped, "create that many tapped Treasure tokens")]
    [InlineData(AttachedCombatDamageEventGame.Equipped, "create that many Blood tokens")]
    [InlineData(AttachedCombatDamageEventGame.Enchanted, "create that many Treasure tokens")]
    [InlineData(AttachedCombatDamageEventGame.Enchanted, "create that many tapped Treasure tokens")]
    [InlineData(AttachedCombatDamageEventGame.Enchanted, "create that many Blood tokens")]
    public async Task AttachedDamageAndPredefinedTokensHaveAWatchedProof(string head, string words)
    {
        const string on = "attached-combat-damage";
        const string then = "predefined-tokens";
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    // Each head is its row's shape, and each words its row's: a game of another shape proves nothing of the row.
    [SlicedTheory]
    [MemberData(nameof(Pairs))]
    public void ThePairIsInTheProductAndClaimed(string on, string head, string then, string words)
    {
        var frame = TriggerProductGame.Frame(head, words);

        Assert.Equal(on, TriggerProduct.EventOf(frame.When)?.Id);
        Assert.Equal(then, TriggerProduct.InstructionOf(frame.Effect)?.Id);
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
    }

    [SlicedTheory]
    [MemberData(nameof(Pairs))]
    public async Task EachEventMakesTheInstructionHappenOnce(string on, string head, string then, string words)
    {
        foreach (var seats in new[] { 2, 4 })
        for (var half = 0; half < Halves(on); half++)
        {
            using var game = Seats(seats);
            await Play(game, game.Alice, game.Alice, on, head, then, words, half: half);
        }
    }

    // CR 108.3, 109.5: the source is Alice's card, Bob controls it; "you" is Bob for every event and instruction.
    [SlicedTheory]
    [MemberData(nameof(Pairs))]
    public async Task TheControllerOfAStolenSourceGetsTheInstruction(string on, string head, string then, string words)
    {
        // CR 702.29a: only the owner of the card in hand can cycle it.
        if (on == "self-cycles") return;
        for (var half = 0; half < Halves(on); half++)
        {
            using var game = Seats(4);
            await Play(game, game.Alice, game.Bob, on, head, then, words, half: half);
        }
    }

    public static TheoryData<string, string, string, string> OptionalPairs()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var pair in Pairs())
            if (pair is [string on, string head, string then, string words]
                && words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal)) data.Add(on, head, then, words);
        return data;
    }

    // CR 603.5, 608.2c: declining skips the optional action and still follows a printed fallback.
    [SlicedTheory]
    [MemberData(nameof(OptionalPairs))]
    public async Task ADeclineDoesWhatTheInstructionSays(string on, string head, string then, string words)
    {
        for (var half = 0; half < Halves(on); half++)
        {
            using var game = Seats(4);
            await Play(game, game.Alice, game.Alice, on, head, then, words, accepts: false, half: half);
        }
    }

    private sealed class NeedsAPlayer : TriggerInstructionRow
    {
        internal override string Id => "needs-a-player";
        internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Source | TriggerOffer.Player;
        internal override bool Records(EffectDef effect) => false;
        internal override bool Matches(EffectDef effect) => false;
    }

    private sealed class OffersTheSource(bool asAPermanent) : TriggerEventRow
    {
        internal override string Id => "offers-the-source";
        internal override TriggerOffer Offers(TriggerDef trigger) =>
            asAPermanent ? TriggerOffer.Source | TriggerOffer.SourcePermanent : TriggerOffer.Source;
        internal override bool Matches(TriggerDef trigger) => false;
    }

    // CR 603.2: an instruction that reads "that player" has nothing to read after an event that names none.
    [Fact]
    public void APairIsAllowedOnlyWhenTheEventOffersAllTheInstructionNeeds()
    {
        var draw = TriggerProductGame.Frame("When this creature dies", "draw a card");

        Assert.False(TriggerProduct.Allows(new OffersTheSource(asAPermanent: true), draw.When, new NeedsAPlayer(), draw.Effect));
    }

    private sealed class OffersNothing : TriggerEventRow
    {
        internal override string Id => "offers-nothing";
        internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.None;
        internal override bool Matches(TriggerDef trigger) => false;
    }

    // CR 113.7a, 115.1: a target measured from the source needs an event that hands it over, in a joined instruction too.
    [Theory]
    [InlineData("destroy target artifact", true)]
    [InlineData("destroy another target artifact", false)]
    [InlineData("destroy target creature blocking this creature", false)]
    [InlineData("draw a card, then destroy another target artifact", false)]
    public void ATargetMeasuredFromTheSourceNeedsTheSource(string words, bool allowed)
    {
        var frame = TriggerProductGame.Frame("Whenever another creature you control enters", words);
        var then = TriggerProduct.InstructionOf(frame.Effect)!;

        Assert.Equal(allowed, TriggerProduct.Allows(new OffersNothing(), frame.When, then, frame.Effect, frame.Targets));
        Assert.True(TriggerProduct.Allows(new OffersTheSource(asAPermanent: false), frame.When, then, frame.Effect, frame.Targets));
    }

    // CR 113.7a, 400.7: a source that died still deals damage, and is no permanent to change.
    [Theory]
    [InlineData("this creature deals 1 damage to each opponent", true)]
    [InlineData("put a +1/+1 counter on this creature", false)]
    [InlineData("this creature gets +2/+1 until end of turn", false)]
    [InlineData("this creature gains flying until end of turn", false)]
    [InlineData("this creature gets +1/+1 and gains trample until end of turn", false)]
    public void ASourceThatIsNoPermanentIsNotChanged(string words, bool allowed)
    {
        var frame = TriggerProductGame.Frame("Whenever another creature you control enters", words);
        var then = TriggerProduct.InstructionOf(frame.Effect)!;

        Assert.Equal(allowed, TriggerProduct.Allows(new OffersTheSource(asAPermanent: false), frame.When, then, frame.Effect));
        Assert.True(TriggerProduct.Allows(new OffersTheSource(asAPermanent: true), frame.When, then, frame.Effect));
    }

    // CR 603.2: "it" is the source after the source's own event and another object after another's, whatever the row offers.
    [Theory]
    [InlineData("Whenever this creature attacks", true)]
    [InlineData("Whenever another creature you control enters", false)]
    [InlineData("Whenever another creature you control dies", false)]
    public void ItIsTheSourceOnlyAfterTheSourcesOwnEvent(string head, bool allowed)
    {
        var when = TriggerProductGame.Frame(head, "draw a card").When;
        var it = new Affected.ThisObject("it");
        EffectDef[] effects =
        [
            new EffectDef.DealDamage(DamagedPlayers.Opponents, QuantityDef.Of(1)) { PrintedSource = "it" },
            new EffectDef.PutCounters(it, CounterType.PlusOnePlusOne, 1),
            new EffectDef.ModifyPt(it, QuantityDef.Of(1), QuantityDef.Of(1), DurationDef.UntilEndOfTurn),
        ];

        Assert.All(effects, effect => Assert.Equal(allowed, TriggerProduct.Allows(
            new OffersTheSource(asAPermanent: true), when, TriggerProduct.InstructionOf(effect)!, effect)));
    }

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
            : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static int Halves(string on) => TriggerEventGame.All.Single(row => row.Id == on).Halves;

    private static Task Play(TestGame game, Majik.Core.Players.Player owner, Majik.Core.Players.Player you, string on, string head,
        string then, string words, bool accepts = true, int half = 0) =>
        TriggerProductGame.Play(game, owner, you, TriggerEventGame.All.Single(row => row.Id == on), head,
            TriggerInstructionGame.All.Single(row => row.Id == then), words, accepts, half);
}
