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
    public static TheoryData<string, string, string, string> Pairs()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var (at, then, head, words) in TriggerProductGame.Candidates())
            if (TriggerProductGame.Allowed(head, words)) data.Add(at.Id, head, then.Id, words);
        return data;
    }

    public static TheoryData<string, string, string, string> ObjectAmountPairs()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var (on, head, then, words) in TriggerProductGame.ObjectAmountPairs)
            data.Add(on, head, then, words);
        return data;
    }

    public static TheoryData<string, string, string, string> MaxSpeedPairs()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var (on, then, head, words) in TriggerProductGame.Candidates()
            .Where(pair => pair.Event.StartsIn(0) == ZoneType.Battlefield && TriggerProductGame.Allowed(pair.Head, pair.Words))
            .DistinctBy(pair => (pair.Instruction.Id, pair.Words)))
            data.Add(on.Id, head, then.Id, words);
        return data;
    }

    [SlicedTheory]
    [MemberData(nameof(MaxSpeedPairs))]
    public async Task MaxSpeedGrantsUseTheOrdinaryEventAndInstruction(string on, string head, string then, string words)
    {
        using var game = Seats(4);
        await TriggerProductGame.Play(game, game.Alice, game.Alice, TriggerEventGame.All.Single(row => row.Id == on), head,
            TriggerInstructionGame.All.Single(row => row.Id == then), words, maxSpeed: true);
    }

    [Theory]
    [MemberData(nameof(ObjectAmountPairs))]
    public async Task TheObjectAmountVariantsAreInTheProduct(string on, string head, string then, string words)
    {
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    [Fact]
    public void OnlyWhatTheEventCannotGiveIsLeftOut()
    {
        var mismatches = new List<string>();
        foreach (var (at, then, head, words) in TriggerProductGame.Candidates())
        {
            var played = TriggerProductGame.Allowed(head, words);
            var instructionReason = then.Excludes(at, head, words);
            var eventReason = at switch
            {
                ControlStateEventGame or SelfCombatDeclarationEventGame or SelfCastOrAttackEventGame => at.Excludes(then, head, words),
                _ => then.ExcludedByEvent(at, head, words),
            };
            var pair = $"{at.Id}/{then.Id}: {head}, {words}";
            var eventFile = at.GetType().Name + ".cs";
            if (played && instructionReason is not null)
                mismatches.Add($"{then.GameFile} excludes a playable pair ({instructionReason}). Narrow it there, or correct "
                    + $"what {eventFile} says the event supplies: {pair}");
            if (played && eventReason is not null)
                mismatches.Add($"{eventFile} excludes a playable pair ({eventReason}): {pair}");
            if (!played && instructionReason is null && eventReason is null)
                mismatches.Add($"Declare the excluded pair in {then.GameFile} or {eventFile}: {pair}");
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    // CR 603.2. What the test games say "it" names, asked of the engine's own antecedent for every head.
    [Fact]
    public void ItNamesTheSourceInTheGamesExactlyWhereTheEngineReadsItSo()
    {
        var heads = TriggerProductGame.Candidates().Where(pair => TriggerProductGame.Allowed(pair.Head, pair.Words))
            .DistinctBy(pair => (pair.Event.Id, pair.Head)).ToArray();
        Assert.NotEmpty(heads);
        Assert.All(heads, pair => Assert.True(
            pair.Event.ItNamesSourceFor(pair.Head) == (TriggerProductGame.Frame(pair.Head, pair.Words).When.Referent is Referent.Source or Referent.DepartedSource),
            $"{pair.Event.GetType().Name}.ItNamesSource differs from the engine's reading of: {pair.Head}"));
    }

    [Theory]
    [InlineData("Whenever this creature deals damage to a creature")]
    [InlineData("Whenever this creature deals combat damage to a player")]
    [InlineData("Whenever an artifact you control enters")]
    [InlineData("Whenever one or more creatures you control enter")]
    [InlineData("Whenever another creature you control dies")]
    [InlineData(BecomesTappedEventGame.Self)]
    public void ExileThatCreatureNeedsOneCreatureOnTheBattlefield(string head) =>
        Assert.False(TriggerProductGame.Allowed(head, ExileThatCreatureInstructionGame.Instruction));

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
    [InlineData("Whenever this creature or another nontoken creature you control enters", "create a token that's a copy of this creature", false)]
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
    [InlineData("When this creature enters", "create X 1/1 red Elemental creature tokens", true)]
    [InlineData("When this creature enters", "create X tapped Treasure tokens", true)]
    [InlineData("Whenever you attack", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever you attack", "create X 1/1 red Elemental creature tokens", false)]
    [InlineData("Whenever you attack", "create X tapped Treasure tokens", false)]
    [InlineData("Whenever one or more creatures attack", "create a 1/1 red Elemental creature token", true)]
    [InlineData("Whenever this creature enters or attacks", "create a 1/1 red Elemental creature token", true)]
    [InlineData("When this creature enters or dies", "create a 1/1 red Elemental creature token", true)]
    // A Role token is an enchantment (CR 111.10): the first row shows the head reads at all.
    [InlineData("Whenever an enchantment you control enters", "you gain 1 life", true)]
    [InlineData("Whenever an enchantment you control enters", "create a Royal Role token attached to another target creature you control", false)]
    [InlineData("Whenever another creature you control enters", "create a Royal Role token attached to another target creature you control", true)]
    public void ATokenNeedsAnEventItCannotMakeAgain(string head, string words, bool allowed) =>
        Assert.Equal(allowed, TriggerProductGame.TryFrame(head, words) is { } frame && TriggerProductGame.Allowed(frame));

    [Theory]
    [InlineData("Whenever another creature you control dies")]
    [InlineData("Whenever another creature you control leaves the battlefield")]
    [InlineData("Whenever a creature an opponent controls dies")]
    [InlineData("Whenever one or more noncreature permanents are returned to hand")]
    public async Task DepartureCountsTheGraveyardAtResolution(string head)
    {
        const string on = "departure";
        const string then = "creature-tokens";
        const string words = DeathTokenBatchInAGameTests.SpiritWords;
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    [Theory]
    [InlineData("Whenever you cast a historic spell")]
    [InlineData("Whenever you cast a legendary spell")]
    public async Task HistoricAndLegendaryCastsCountTheControllersGraveyard(string head)
    {
        const string on = "your-cast";
        const string then = "creature-tokens";
        const string words = DeathTokenBatchInAGameTests.SpiritWords;
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    [Theory]
    [InlineData("creature-tokens", "create a 1/1 red Elemental creature token")]
    [InlineData("controlled-creature-group-counters", "put a +1/+1 counter on each creature you control")]
    [InlineData("copy-cast", CopyCastRow.Words)]
    [InlineData("copy-triggering-cast-or-draw", CopyTriggeringCastInAGameTests.Instruction)]
    public async Task TargetedCastsFeedTheSharedInstructions(string then, string words)
    {
        const string on = "your-cast";
        const string head = "Whenever you cast an instant or sorcery spell that targets a creature";
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    [Fact]
    public void EveryRowHasAGameOfItsSide()
    {
        Assert.Equal(TriggerProduct.Events.Select(row => row.Id), TriggerEventGame.All.Select(game => game.Id));
        Assert.Equal(TriggerProduct.Instructions.Select(row => row.Id), TriggerInstructionGame.All.Select(game => game.Id));
    }

    [Theory]
    [InlineData("combat-hit-poison", "that player gets a poison counter")]
    [InlineData("whole-hand-redraw", "that player discards all the cards in their hand, then draws that many cards")]
    [InlineData("discard-then-draw", "that player discards a card at random. If the player does, they draw a card")]
    [InlineData("creature-tokens", "create that many 1/1 green Insect creature tokens")]
    [InlineData("predefined-tokens", "create that many tapped Treasure tokens")]
    public async Task APlayerHitFeedsTheSharedInstruction(string then, string words)
    {
        const string on = "watched-damage";
        const string head = WatchedDamageEventGame.SelfHitsPlayer;
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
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

    [Theory]
    [InlineData("self-entry", "When this creature enters")]
    [InlineData("self-attack", "Whenever this creature attacks")]
    [InlineData("self-death", "When this creature dies")]
    public async Task SourceBoundExilePairsHaveAWatchedProof(string on, string head)
    {
        const string then = "exile-target";
        const string words = "exile target artifact until this permanent leaves the battlefield";
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    [Theory]
    [InlineData("self-entry", "When this creature enters")]
    [InlineData("self-entry-or-leave", "When this creature enters or leaves the battlefield")]
    [InlineData("your-cast", "Whenever you cast a Merfolk spell")]
    public async Task TheResolutionChoiceWorksAcrossEventHosts(string on, string head)
    {
        const string then = "tap-or-untap";
        const string words = "you may tap or untap another target creature";
        ThePairIsInTheProductAndClaimed(on, head, then, words);
        await EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }

    [Fact]
    public async Task ThePrintedSwitchRowsBelongToTheTriggerProduct()
    {
        var pairs = TriggerProductGame.Candidates()
            .Where(pair => pair.Instruction is SwitchPowerAndToughnessInstructionGame
                && TriggerProductGame.Allowed(pair.Head, pair.Words)).ToArray();
        Assert.Equal(5, pairs.Length);
        foreach (var (at, then, head, words) in pairs)
        {
            ThePairIsInTheProductAndClaimed(at.Id, head, then.Id, words);
            await EachEventMakesTheInstructionHappenOnce(at.Id, head, then.Id, words);
            await TheControllerOfAStolenSourceGetsTheInstruction(at.Id, head, then.Id, words);
            if (words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal))
                await ADeclineDoesWhatTheInstructionSays(at.Id, head, then.Id, words);
        }
    }

    // Every new event meets every instruction, so the product outgrows the default number of slices.
    private const int PairSlices = 128;

    // Each head is its row's shape, and each words its row's: a game of another shape proves nothing of the row.
    [SlicedTheory(Slices = PairSlices)]
    [MemberData(nameof(Pairs))]
    public void ThePairIsInTheProductAndClaimed(string on, string head, string then, string words)
    {
        var frame = TriggerProductGame.Frame(head, words);

        Assert.Equal(on, TriggerProduct.EventOf(frame.When)?.Id);
        Assert.Equal(then, TriggerProduct.InstructionFor(frame)?.Id);
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
        if (on == "object-attack" && then == "turn-change-that")
        {
            Assert.IsType<WatchedEventPartition>(TriggeredLinePartition.OwnerOf(frame));
            Assert.Null(TriggerProduct.OwnEventRowOf(frame));
        }
    }

    [SlicedTheory(Slices = PairSlices)]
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
    [SlicedTheory(Slices = PairSlices)]
    [MemberData(nameof(Pairs))]
    public async Task TheControllerOfAStolenSourceGetsTheInstruction(string on, string head, string then, string words)
    {
        // CR 400.3, 702.29a: the card in its owner's graveyard or hand has no other controller.
        if (TriggerEventGame.All.Single(row => row.Id == on).SourceStartsIn == ZoneType.Graveyard
            || on == "self-cycles") return;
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
