using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Activating;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The graveyard return chooses exactly one card. Both printed alternatives, ownership, costs, and
/// the identity of the graveyard object are checked through ordinary activations and priority.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(GraveyardReturnActivationFamily.FamilyName)]
public sealed partial class GraveyardReturnActivationInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + GraveyardReturnActivationFamily.FamilyName;
    private const string Haven = "Haven of the Spirit Dragon";
    private const string Dragon = "Shivan Dragon";
    private const string Changeling = "Universal Automaton";
    internal const string Ugin = "Ugin, the Spirit Dragon";
    private static readonly GraveyardReturnActivationFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static bool Selects(CardEntity card) => GeneratedCardInventory.Contains(card.Name);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var data = new TheoryData<LineReading>();
        foreach (var reading in new GraveyardReturnActivationProof().PoolReadings) data.Add(reading);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_TheReadingPaysItsCostsAndReturnsAQualifiedCard(LineReading reading) =>
        ProofRunner.For(new GraveyardReturnActivationProof()).Baseline(reading);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedActivation(string name) => PlayCard(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_TheControllerChoosesFromTheirGraveyard() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_TheThirdSeatUsesItsOwnGraveyard() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_TheCopiedAbilityWorksForItsController() => Sweep(Variant.Copy);

    private Task Sweep(Variant variant) => new GraveyardReturnActivationProof().Sweep("", variant, PlayCard, output);

    private static async Task PlayCard(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle().Subject;
        var shape = Family.PartitionOf(line.Reading);
        if (shape is "bottom-then-draw" or "announced-return" or "opponent-picks")
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            GraveyardReturnActivationProof.PutForeignDecoy(game, table.You);
            await GraveyardReturnActivationProof.PlaySharedReturn(game, table.You, table.Put(name), shape);
            return;
        }
        foreach (var choice in new[] { Dragon, Ugin, Changeling })
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var you = table.You;
            var source = table.Put(name);
            var dragon = game.Place(you, Dragon, ZoneType.Graveyard);
            var ugin = game.Place(you, Ugin, ZoneType.Graveyard);
            var changeling = game.Place(you, Changeling, ZoneType.Graveyard);
            var kindred = game.Place(you, "Nameless Inversion", ZoneType.Graveyard);
            game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            game.Place(you, "Karn Liberated", ZoneType.Graveyard);
            game.Place(you, "Ugin's Conjurant", ZoneType.Graveyard);
            foreach (var other in game.Players.Where(p => p != you))
            {
                game.Place(other, Dragon, ZoneType.Graveyard);
                game.Place(other, Ugin, ZoneType.Graveyard);
            }

            CurrentCharacteristics.HasSubtype(kindred, CardSubtype.Dragon).Should().BeTrue();
            CurrentCharacteristics.HasType(kindred, CardType.Creature).Should().BeFalse();
            var expected = new[] { dragon, ugin, changeling };
            var activation = ReturnAbility(source);
            Candidates(game, you, source).Should().BeEquivalentTo(expected);
            var target = expected.Single(card => card.Name == choice);
            game.AddMana(you, line.Parameters.Split(';')[0]);
            var taps = game.Record<PermanentTappedEvent>();

            (await game.ActivateAsync(you, activation, target)).Should().BeTrue();
            taps.Should().ContainSingle().Which.Permanent.Should().BeSameAs(source);
            if (!source.IsToken)
                source.Owner!.Zones.Graveyard.GetCards().Should().Contain(source);
            you.ManaPool.IsEmpty.Should().BeTrue();
            target.Zone.Should().Be(ZoneType.Graveyard);
            game.Services.Stack.GetAll().Should().ContainSingle();
            await game.ResolveAsync();
            you.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(target);
            expected.Where(card => card != target).Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
            game.Players.Where(p => p != you).Should().OnlyContain(p => p.Zones.Hand.Count == 0);
        }
    }

    [Theory]
    [InlineData(2, Dragon)]
    [InlineData(2, Ugin)]
    [InlineData(4, Dragon)]
    [InlineData(4, Ugin)]
    public async Task APlayersGame_AdmitsHavenAndPaysForItsPrintedReturn(int seats, string choice)
    {
        CardPlayability.RefusedIn([Haven], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        CardRecords.All[Haven].Lines.Should().OnlyContain(line => line.IsProved);
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, Haven, ZoneType.Hand);
        var pair = new[] { "Wastes", "Forest" }.Select(name => (Permanent)game.Place(you, name)).ToArray();
        var target = game.Place(you, choice, ZoneType.Graveyard);

        (await game.ActAsync(you, new PriorityAction.PlayLand(source))).Should().BeTrue();
        (await game.ActivateAsync(you, ReturnAbility(source), target)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        pair.Should().OnlyContain(land => land.IsTapped, "Haven cannot pay its own mana cost and also tap for the return");
        await game.ResolveAsync();
        you.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(target);
    }

    [Fact]
    public async Task NoTargetOrOneManaFewerLeavesAllCostsUnpaid()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Haven);
        var other = (Permanent)game.Place(you, "Wastes");
        game.Place(game.Bob, Ugin, ZoneType.Graveyard);
        game.Place(you, "Nameless Inversion", ZoneType.Graveyard);
        var ability = ReturnAbility(source);

        Candidates(game, you, source).Should().BeEmpty();
        (await game.ActivateAsync(you, ability)).Should().BeFalse();
        var own = game.Place(you, Dragon, ZoneType.Graveyard);
        Candidates(game, you, source).Should().ContainSingle().Which.Should().BeSameAs(own);
        (await game.ActivateAsync(you, ability, own)).Should().BeFalse();
        (source.IsTapped, other.IsTapped).Should().Be((false, false));
        source.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyMillStillReturnsAnEarlierNonlandIfThereIsOne(bool hasNonland)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var source = game.Place(you, "Tasigur, the Golden Fang");
        var chooser = game.Players[^1];
        var land = game.Place(you, "Forest", ZoneType.Graveyard);
        var older = hasNonland ? game.Place(you, "Opt", ZoneType.Graveyard) : null;
        var asked = false;
        game.Script(you).QueueChoice(options =>
        {
            asked = true;
            Assert.Contains(chooser, options);
            return [chooser];
        });
        game.AddMana(you, "{2}{G}{U}");

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(hasNonland, asked);
        Assert.Empty(you.Zones.Library.GetCards());
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        if (older is null) Assert.Empty(you.Zones.Hand.GetCards());
        else Assert.Same(older, Assert.Single(you.Zones.Hand.GetCards()));
    }

    [Fact]
    public async Task TheClientBotUsesAnAffordableXAndReturnsALandForReanimation()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, seed: 1, dave: seat, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, new BotPlayerAgent(you, new BotConfig("Midrange")));
        game.SetTurn(you);
        var source = game.Place(you, "Tameshi, Reality Architect");
        foreach (var name in new[] { "Plains", "Island", "Forest" }) game.Place(you, name);
        var affordable = game.Place(you, "Mind Stone", ZoneType.Graveyard);
        var costly = game.Place(you, "Gilded Lotus", ZoneType.Graveyard);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var preview = ActivationTargetPreview.Single(ability, game.Context(), game.Services.Effects);
        Assert.NotNull(preview);
        Assert.Same(affordable, Assert.Single(preview.LegalCandidates));

        await game.PlayOnAsync(you, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Battlefield, affordable.Zone);
        Assert.Equal(ZoneType.Graveyard, costly.Zone);
    }

    [Fact]
    public async Task ASeededFourSeatGamePlaysWithBothBotsAndFiveGraveyardReturns()
    {
        var supply = new TestSeat(Deck: ScenarioKit.Library);
        const int seed = 352461493;
        using var game = new TestGame(supply, supply, supply, seed: seed, dave: supply, playersGame: true);
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var player = game.Players[seat];
            game.SetAgent(player, seat % 2 == 0 ? new HeuristicBotAgent()
                : new BotPlayerAgent(player, new BotConfig("Midrange")));
            game.Place(player, "Grizzly Bears");
            game.Place(player, "Plains");
            game.Place(player, "Forest");
            game.Place(player, "Island");
            game.Place(player, "Island");
            game.Place(player, "Mind Stone", ZoneType.Graveyard);
        }
        game.Place(game.Alice, "Tameshi, Reality Architect");
        game.Place(game.Alice, "Conjurer's Bauble");
        game.Place(game.Bob, "Tasigur, the Golden Fang");
        game.Place(game.Carol, "Rancor", ZoneType.Hand);
        game.Place(game.Players[^1], "Launch", ZoneType.Hand);
        var changes = game.Record<Majik.Core.Events.CardMovedEvent>();

        await game.PlayFromStartAsync(turns: 16).WaitAsync(HangGuard.Bound);

        Assert.Contains(changes, move => move.FromZone == ZoneType.Graveyard
            && move.ToZone is ZoneType.Hand or ZoneType.Library or ZoneType.Battlefield);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheBotPickingForAnOpponentReadsEachCandidateOnce(int count)
    {
        using var game = new TestGame();
        var cards = Enumerable.Range(0, count).Select(index => (object)game.Place(game.Alice,
            index == count - 1 ? "Opt" : "Serra Angel", ZoneType.Graveyard)).ToArray();
        var candidates = new MeasuredCandidates(cards);
        var request = new ChoiceRequest(ChoiceKind.PickOne, "Choose for the other player", Candidates: candidates,
            Min: 1, Max: 1, ForAnother: new PickForAnother(game.Alice, PickedHelpThem: true));

        Assert.Equal(count != 0, PickForAnotherPlayer.TryChoose(request, out var pick));
        Assert.Equal(count, candidates.Visits);
        if (count > 0) Assert.Same(cards[^1], Assert.Single(pick));

        const int repetitions = 32;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var attempt = 0; attempt < repetitions; attempt++)
                PickForAnotherPlayer.TryChoose(request, out _);
        }).AtMost(256 * repetitions);
        output.WriteLine($"{count} candidates: {count} visits, {bytes / repetitions} allocated bytes per pick");
    }

    private sealed class MeasuredCandidates(object[] cards) : IReadOnlyList<object>
    {
        public int Visits { get; private set; }
        public int Count => cards.Length;
        public object this[int index]
        {
            get
            {
                Visits++;
                return cards[index];
            }
        }

        public IEnumerator<object> GetEnumerator()
        {
            for (var index = 0; index < Count; index++) yield return this[index];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheChosenObjectIsHeld_EvenWhenTwoCardsShareItsName(bool moveAwayAndBack)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Haven);
        var first = game.Place(game.Alice, Dragon, ZoneType.Graveyard);
        var chosen = game.Place(game.Alice, Dragon, ZoneType.Graveyard);
        var before = chosen.Ref;
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, ReturnAbility(source), chosen)).Should().BeTrue();

        if (moveAwayAndBack)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(chosen, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Graveyard);
            chosen.Ref.Should().NotBe(before);
        }

        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Graveyard);
        chosen.Zone.Should().Be(moveAwayAndBack ? ZoneType.Graveyard : ZoneType.Hand);
        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task TheSacrificedLandMayReturnUnderItsOwnerWhileTheAbilityKeepsItsController()
    {
        using var game = new TestGame();
        var source = ScenarioKit.Steal(game, game.Bob, game.Alice, Haven);
        var own = game.Place(game.Alice, Ugin, ZoneType.Graveyard);
        var foreign = game.Place(game.Bob, Ugin, ZoneType.Graveyard);
        game.AddMana(game.Alice, "2");
        var before = source.Ref;
        (await game.ActivateAsync(game.Alice, ReturnAbility(source), own)).Should().BeTrue();
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(source);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Bob);
        source.Ref.Should().NotBe(before);

        await game.ResolveAsync();
        source.Controller.Should().BeSameAs(game.Bob);
        own.Zone.Should().Be(ZoneType.Hand);
        foreign.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task ExilingTheSacrificedLandStillReturnsTheTarget()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, "Leyline of the Void");
        var source = (Permanent)game.Place(game.Alice, Haven);
        var target = game.Place(game.Alice, Dragon, ZoneType.Graveyard);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, ReturnAbility(source), target)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(Haven, Ugin)]
    [InlineData("Buried Ruin", "Mind Stone")]
    public async Task TwoNestedForksOfferAndResolveTheActivationWithTheirOwnObjects(string name, string card)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var target = game.Place(game.Alice, card, ZoneType.Graveyard);
        game.AddMana(game.Alice, "2");
        var first = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var payingAgent = new ScriptedAgent { PlainAnswers = true };
        var nested = SandboxGame.From(first.Game.Players, new GameRandom(2), player =>
                player.Id == game.Alice.Id ? payingAgent : new ScriptedAgent { PlainAnswers = true },
            first.Game.Services.Stack, first.Game.Services.TurnState, first.Game.Services.Cards);
        first.State.IsComplete.Should().BeTrue();
        nested.State.IsComplete.Should().BeTrue();

        using (nested.Driver.Open())
        {
            var payer = nested.Game.Players[0];
            var copySource = (Permanent)nested.State.CardMap[source.InstanceId];
            payingAgent.QueueTargets([nested.State.CardMap[target.InstanceId]]);
            nested.Driver.SetPosition(payer, 1, StepStateType.PreCombatMain);
            (await nested.Driver.ActAsync(payer, new PriorityAction.ActivateAbility(ReturnAbility(copySource), [])))
                .Should().BeTrue(string.Join(", ", payingAgent.ActionsReversed));
            copySource.Zone.Should().Be(ZoneType.Graveyard);
            nested.State.CardMap[target.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            await nested.Driver.PriorityRoundAsync();
        }

        nested.State.CardMap[target.InstanceId].Zone.Should().Be(ZoneType.Hand);
        nested.State.CardMap[source.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        first.State.CardMap[target.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        first.State.CardMap[source.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        target.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        (await game.ActivateAsync(game.Alice, ReturnAbility(source), target)).Should().BeTrue();
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task AStackSuppliedForkReportsThePaidActivationAsUnsupported()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Haven);
        var target = game.Place(game.Alice, Dragon, ZoneType.Graveyard);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, ReturnAbility(source), target)).Should().BeTrue();
        var originalEntry = game.Services.Stack.GetEntryIds().Single();

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        fork.State.StackCopyIssues.Should().Equal(new StackCopyIssue(0, originalEntry, StackCopyKind.Activation,
            StackCopyReason.UnsupportedActivation));
        Assert.Throws<IncompleteStackCopyException>(() => fork.Driver);

        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    private static ActivatedAbility ReturnAbility(ICard source) => source.Abilities.OfType<ActivatedAbility>()
        .Should().ContainSingle(ability => ability.Definition is ActivatedAbilityDef
            && (((ActivatedAbilityDef)ability.Definition).Effect is EffectDef.ReturnCardFromGraveyard
                || ((ActivatedAbilityDef)ability.Definition).Effect is EffectDef.ReturnFromGraveyard)).Subject;

    private static IReadOnlyList<object> Candidates(TestGame game, Player you, Permanent source) =>
        TargetEvaluator.Candidates(ReturnAbility(source).TargetRequests.Single().Spec, game.Context(), new TargetChooser(you, source));
}
