using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Sarkhan, Soul Aflame (#350731739 slice C): "Whenever a Dragon you control enters, you may have Sarkhan become a copy
/// of it until end of turn, except its name is Sarkhan, Soul Aflame and it's legendary in addition to its other types."</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SarkhanBecomeCopyInAGameTests
{
    private const string Partition = EntryBecomeCopyPartition.Name;
    private const string Family = "line." + TriggeredLineFamily.FamilyName;

    private const string CardName = "Sarkhan, Soul Aflame";
    private const string Shivan = "Shivan Dragon";

    private static Creature Sarkhan(TestGame game, Player? controller = null) =>
        (Creature)game.Place(controller ?? game.Alice, CardName);

    private static async Task<Creature> Enter(TestGame game, Player player, string name) =>
        (Creature)await game.EnterAsync(player, name);

    private static void Accept(TestGame game, Player? player = null) => game.Script(player ?? game.Alice).QueueYesNo(true);

    private static int Asked(TestGame game, Player? player = null) => game.Script(player ?? game.Alice).YesNoAsked.Count;

    private static async Task<(TestGame Game, Creature Sarkhan)> Copied(string dragon = Shivan)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat);
        var sarkhan = Sarkhan(game);
        Accept(game);
        await game.EnterAsync(game.Alice, dragon);
        await game.ResolveAsync();
        return (game, sarkhan);
    }

    private static void ShouldBeShivan(Creature sarkhan)
    {
        sarkhan.Power.Should().Be(5);
        sarkhan.Toughness.Should().Be(5);
        CurrentCharacteristics.HasSubtype(sarkhan, CardSubtype.Dragon).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(sarkhan, CardSubtype.Human).Should().BeFalse();
        sarkhan.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    private static void ShouldBePrinted(Creature sarkhan)
    {
        sarkhan.Power.Should().Be(2);
        sarkhan.Toughness.Should().Be(4);
        CurrentCharacteristics.HasSubtype(sarkhan, CardSubtype.Human).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(sarkhan, CardSubtype.Dragon).Should().BeFalse();
        sarkhan.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Fact]
    public async Task AcceptingCopiesTheDragonButKeepsNameAndAddsLegendary()
    {
        var (game, sarkhan) = await Copied();
        using var _ = game;

        ShouldBeShivan(sarkhan);
        CardNames.Current(sarkhan).Display.Should().Be(CardName);
        sarkhan.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        game.Services.Effects.EffectiveColors(sarkhan).Should().BeEquivalentTo([ManaColor.Red]);
        sarkhan.Abilities.OfType<IActivatedAbility>().Should().ContainSingle();
        Asked(game).Should().Be(1);
    }

    [Fact]
    public async Task DecliningChangesNothing()
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        game.Script(game.Alice).QueueYesNo(false);
        await game.EnterAsync(game.Alice, Shivan);
        await game.ResolveAsync();

        ShouldBePrinted(sarkhan);
        Asked(game).Should().Be(1);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AtCleanupThePrintedValuesAndBothLinesReturn()
    {
        var (game, sarkhan) = await Copied();
        using var _ = game;

        await game.RunTurnAsync(game.Alice);

        ShouldBePrinted(sarkhan);
        sarkhan.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        game.SetTurn(game.Alice);
        var cheaper = game.Place(game.Alice, Shivan, ZoneType.Hand);
        game.AddMana(game.Alice, "3RR");
        Accept(game);
        (await game.CastAsync(game.Alice, cheaper)).Should().BeTrue("Dragon spells cost {1} less again");
        await game.ResolveAsync();
        ShouldBeShivan(sarkhan);
    }

    [Fact]
    public async Task WhileACopyDragonSpellsCostFullAndANewDragonDoesNotTrigger()
    {
        var (game, sarkhan) = await Copied();
        using var _ = game;
        game.SetTurn(game.Alice);
        var dragon = game.Place(game.Alice, Shivan, ZoneType.Hand);
        game.AddMana(game.Alice, "3RR");
        (await game.CastAsync(game.Alice, dragon)).Should().BeFalse("the reduction went with the printed ability (CR 707.2)");

        await game.EnterAsync(game.Alice, "Thundermaw Hellkite");
        await game.ResolveAsync();

        Asked(game).Should().Be(1);
        ShouldBeShivan(sarkhan);
    }

    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADragonThatLeftIsStillCopiedFromItsLastKnownValues(ZoneType to)
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        Accept(game);
        var dragon = await Enter(game, game.Alice, Shivan);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Leave(dragon, to);
        await game.ResolveAsync();

        Asked(game).Should().Be(1);
        ShouldBeShivan(sarkhan);
        CardNames.Current(sarkhan).Display.Should().Be(CardName);
    }

    [Fact]
    public async Task ADragonThatReturnedAsSomethingElseIsReadAsItWas()
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        var model = game.Place(game.Bob, Shivan);
        var other = game.Place(game.Bob, "Brimstone Dragon");
        game.Script(game.Alice).QueueFromPile(model);
        var clone = await Enter(game, game.Alice, "Clone");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        game.Leave(clone, ZoneType.Exile);
        game.Script(game.Alice).QueueFromPile(other);
        game.Script(game.Alice).QueueYesNo(false);
        Accept(game);
        await game.EnterAsync(game.Alice, clone);
        await game.ResolveAsync();

        // The second entry's trigger resolves first and is declined; the first one reads the Shivan copy that left.
        game.Script(game.Alice).YesNoAsked.Should().Equal(
            $"Have {CardName} become a copy of Brimstone Dragon?", $"Have {CardName} become a copy of {Shivan}?");
        ShouldBeShivan(sarkhan);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAbsentSarkhanIsNotAskedAndTheNewOneIsUnaffected(bool blink)
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        await game.EnterAsync(game.Alice, Shivan);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Leave(sarkhan, ZoneType.Exile);
        if (blink) await game.EnterAsync(game.Alice, sarkhan);
        await game.ResolveAsync();

        Asked(game).Should().Be(0);
        if (blink) ShouldBePrinted(sarkhan);
        else sarkhan.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheAbilitysControllerDecidesAfterSarkhanChangesControl()
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        Accept(game);
        await game.EnterAsync(game.Alice, Shivan);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(sarkhan, game.Bob));
        await game.ResolveAsync();

        Asked(game).Should().Be(1);
        Asked(game, game.Bob).Should().Be(0);
        sarkhan.Controller.Should().BeSameAs(game.Bob);
        ShouldBeShivan(sarkhan);
    }

    [Fact]
    public async Task OnlyYourDragonsTriggerIt()
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        await game.EnterAsync(game.Bob, Shivan);
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        Asked(game).Should().Be(0);
        ShouldBePrinted(sarkhan);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task TwoDragonsEnteringTogetherGiveTwoTriggers(bool first, bool second)
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        var shivan = game.Place(game.Alice, Shivan, ZoneType.Hand);
        var brimstone = game.Place(game.Alice, "Brimstone Dragon", ZoneType.Hand);
        await game.Services.Zones.MoveCardsToAsync(
            [new(shivan, ZoneType.Battlefield), new(brimstone, ZoneType.Battlefield)],
            new ResolutionContext(game.Alice, null, game.Context(game.Alice), []));
        game.Services.Triggers.QueuedSince(0).Should().HaveCount(2);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var resolvesFirst = ((TriggeredAbility)game.Services.Stack.Top!).TriggeringObject!.Card;
        var resolvesLast = resolvesFirst == shivan ? brimstone : shivan;
        game.Script(game.Alice).QueueYesNo(first);
        game.Script(game.Alice).QueueYesNo(second);
        await game.ResolveAsync();

        Asked(game).Should().Be(2);
        // The later-resolving copy has the later timestamp (CR 613.7); a decline leaves the earlier one.
        var winner = second ? resolvesLast : resolvesFirst;
        sarkhan.Power.Should().Be(((Creature)winner).Power);
        sarkhan.Toughness.Should().Be(((Creature)winner).Toughness);
    }

    [Fact]
    public async Task ADragonTokenAndADragonThatIsItselfACopyGiveTheirCopiableValues()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat);
        var sarkhan = Sarkhan(game);
        var model = (Permanent)game.Place(game.Bob, "Brimstone Dragon");
        Accept(game);
        TokenFactory.CreateCopies(model, game.Alice);
        await game.ResolveAsync();
        sarkhan.Power.Should().Be(6);
        sarkhan.Toughness.Should().Be(6);

        await game.RunTurnAsync(game.Alice);
        game.Script(game.Alice).QueueFromPile(game.Place(game.Bob, Shivan));
        Accept(game);
        await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        ShouldBeShivan(sarkhan);
        CardNames.Current(sarkhan).Display.Should().Be(CardName);
    }

    [Fact]
    public async Task CountersPumpsAndAurasAreNotCopied()
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        var dragon = await Enter(game, game.Alice, Shivan);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        dragon.Counters.Add(CounterType.PlusOnePlusOne, 3);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(dragon, 2, 2));
        game.Place(game.Alice, "Holy Strength");
        Accept(game);
        await game.ResolveAsync();

        sarkhan.Power.Should().Be(5);
        sarkhan.Toughness.Should().Be(5);
        sarkhan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task DamageCountersTappedAndSicknessStayAndLethalDamageKills(int damage)
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        sarkhan.ClearSummoningSickness();
        sarkhan.Tap();
        sarkhan.Counters.Add(CounterType.MinusOneMinusOne, 1);
        sarkhan.TakeDamage(damage);
        Accept(game);
        await game.EnterAsync(game.Alice, Shivan);
        await game.ResolveAsync();

        if (damage < 4)
        {
            sarkhan.Zone.Should().Be(ZoneType.Battlefield);
            sarkhan.Damage.Should().Be(damage);
            sarkhan.Power.Should().Be(4);
            sarkhan.IsTapped.Should().BeTrue();
            sarkhan.HasSummoningSickness.Should().BeFalse();
        }
        else
        {
            sarkhan.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData("Thundermaw Hellkite")]
    [InlineData("Furyborn Hellkite")]
    public async Task NoEntryTriggerOrEntersWithReplacementHappensForSarkhan(string dragon)
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        sarkhan.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var flyer = (Creature)game.Place(game.Bob, "Birds of Paradise");
        Accept(game);
        await game.EnterAsync(game.Alice, dragon);
        await game.ResolveAsync();

        sarkhan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        flyer.Damage.Should().BeLessThanOrEqualTo(dragon == "Thundermaw Hellkite" ? 1 : 0);
        Asked(game).Should().Be(1);
    }

    [Fact]
    public async Task TheCopiedAttackTriggerAndActivatedAbilityWorkForSarkhansController()
    {
        var (game, sarkhan) = await Copied("Two-Headed Hellkite");
        using var _ = game;
        sarkhan.ClearSummoningSickness();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var hand = game.Alice.Zones.Hand.Count;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(sarkhan, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        game.Alice.Zones.Hand.Count.Should().BeGreaterThanOrEqualTo(hand + 2);
    }

    [Fact]
    public async Task APermanentThatCopiesSarkhanKeepsTheDragonsValuesPastCleanup()
    {
        var (game, sarkhan) = await Copied();
        using var _ = game;
        game.Script(game.Bob).QueueFromPile(sarkhan);
        var clone = await Enter(game, game.Bob, "Clone");
        await game.ResolveAsync();

        ShouldBeShivan(clone);
        CardNames.Current(clone).Display.Should().Be(CardName);
        clone.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        await game.RunTurnAsync(game.Alice);
        ShouldBeShivan(clone);
        ShouldBePrinted(sarkhan);
    }

    [Fact]
    public async Task ATokenCopyOfSarkhanUnderTheSameControllerMeetsTheLegendRule()
    {
        var (game, sarkhan) = await Copied();
        using var _ = game;
        TokenFactory.CreateCopies(sarkhan, game.Alice);
        game.CheckStateBasedActions();

        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => CardNames.Current(card).Display == CardName).Should().Be(1);
    }

    [Fact]
    public async Task SarkhanEnteringAsADragonTriggersOnceOnItself()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(
            bears, ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl, CardSubtype.Dragon));
        Accept(game);
        var sarkhan = await Enter(game, game.Alice, CardName);
        await game.ResolveAsync();

        Asked(game).Should().Be(1);
        sarkhan.Zone.Should().Be(ZoneType.Battlefield);
        sarkhan.Power.Should().Be(2);
    }

    [Fact]
    public async Task AControllerWhoConcedesTakesTheTriggerWithThem()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var sarkhan = Sarkhan(game);
        await game.EnterAsync(game.Alice, Shivan);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        Asked(game).Should().Be(0);
        sarkhan.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task ThePrintedLineCopiesTheEnteringDragon(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheAbilityBreaksTheGame(LineReading reading) =>
        Assert.True(await ProofRunner.For(new TriggeredLineProof()).KillsLineRemoval(reading));

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task EachChangedWordingBreaksTheGame(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutants = runner.Mutations(reading).Cast<LineReading>().ToArray();
        mutants.Should().OnlyHaveUniqueItems().And.NotContain(reading).And.NotBeEmpty();
        foreach (var mutant in mutants)
            (await runner.Kills(reading, mutant)).Should().BeTrue(mutant.Parameters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCardIsAdmitted(int seats) =>
        CardPlayability.RefusedIn([CardName], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatsSarkhanAnswersOnlyToTheirOwnDragons()
    {
        using var game = new TestGame(carol: new());
        var sarkhan = Sarkhan(game, game.Carol);
        await game.EnterAsync(game.Alice, Shivan);
        await game.EnterAsync(game.Bob, "Brimstone Dragon");
        await game.ResolveAsync();
        Asked(game, game.Carol).Should().Be(0);

        Accept(game, game.Carol);
        await game.EnterAsync(game.Carol, Shivan);
        await game.ResolveAsync();

        Asked(game, game.Carol).Should().Be(1);
        ShouldBeShivan(sarkhan);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task APreventedEntryDoesNotTriggerAndAnEntersAsCopyDragonDoes()
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        var prevented = (Creature)game.Place(game.Alice, Shivan, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == prevented && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        await game.EnterAsync(game.Alice, prevented);
        await game.ResolveAsync();
        Asked(game).Should().Be(0);

        game.Script(game.Alice).QueueFromPile(game.Place(game.Bob, Shivan));
        Accept(game);
        await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();

        Asked(game).Should().Be(1);
        ShouldBeShivan(sarkhan);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyOfSarkhanUnderAnotherPlayerCopiesForItself()
    {
        using var game = new TestGame();
        var original = Sarkhan(game);
        var token = (Creature)TokenFactory.CreateCopies(original, game.Bob).Single();
        Accept(game, game.Bob);
        await game.EnterAsync(game.Bob, Shivan);
        await game.ResolveAsync();

        ShouldBeShivan(token);
        CardNames.Current(token).Display.Should().Be(CardName);
        ShouldBePrinted(original);
        Asked(game).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkAndAForkOfItResolveLikeTheGameItCameFrom(bool stacked)
    {
        using var game = new TestGame();
        var sarkhan = Sarkhan(game);
        await game.EnterAsync(game.Alice, Shivan);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var first = SandboxGame.From(game.Players, new GameRandom(350731739), _ => Accepting(),
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        first.State.IsComplete.Should().BeTrue();
        var second = SandboxGame.From(first.Game.Players, new GameRandom(350731739), _ => Accepting(),
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        second.State.IsComplete.Should().BeTrue();

        using (first.UncheckedDriver.Open()) await first.UncheckedDriver.PriorityRoundAsync();
        using (second.UncheckedDriver.Open()) await second.UncheckedDriver.PriorityRoundAsync();
        var copies = new[]
        {
            (Creature)first.State.CardMap[sarkhan.InstanceId],
            (Creature)second.State.CardMap[first.State.CardMap[sarkhan.InstanceId].InstanceId],
        };
        ShouldBeShivan(copies[0]);
        ShouldBeShivan(copies[1]);
        ShouldBePrinted(sarkhan);

        Accept(game);
        await game.ResolveAsync();
        ShouldBeShivan(sarkhan);
    }

    [Fact]
    public async Task AForkOfTheCopyInForceKeepsItAndEndsItAtCleanup()
    {
        var (game, sarkhan) = await Copied();
        using var _ = game;
        var fork = SandboxGame.From(game.Players, new GameRandom(350731739), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();

        var copied = (Creature)fork.State.CardMap[sarkhan.InstanceId];
        ShouldBeShivan(copied);
        CardNames.Current(copied).Display.Should().Be(CardName);
        copied.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.Game.Players[0], 1, StepStateType.PostCombatMain);
            await fork.Driver.RunTurnAsync(fork.Game.Players[0], 2);
        }
        ShouldBePrinted(copied);
        ShouldBeShivan(sarkhan);
    }

    private static ScriptedAgent Accepting()
    {
        var agent = new ScriptedAgent { PlainAnswers = true };
        agent.QueueYesNo(true);
        return agent;
    }

    private const int ReplaySeed = 350731739;

    [Fact]
    public async Task SavedGamesReplayFromTheSpellTheTriggerTheOfferAndTheCopy()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = Position();
        var sarkhan = (Creature)live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == CardName);
        var dragon = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Shivan);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(ReplaySeed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(dragon.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);

        var saved = new List<(string At, GameSnapshot Snapshot, PromptDto Prompt)>();
        void Save(string at)
        {
            if (saved.All(point => point.At != at))
                saved.Add((at, JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!, prompt));
        }
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(dragon));
        while (sarkhan.Power != 5)
        {
            if (IsOffer(prompt)) Save("offer");
            else if (live.LiveStack.Top is Majik.Core.Spells.ISpell) Save("spell");
            else if (live.LiveStack.Top is TriggeredAbility) Save("trigger");
            prompt = await Answer(live, prompts, prompt);
        }
        Save("copy");
        saved.Select(point => point.At).Should().Equal("spell", "trigger", "offer", "copy");

        var expected = await Finish(live, prompts, prompt);
        foreach (var point in saved)
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
            using var replay = await GameFacade.FromSnapshot(point.Snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            var finished = await Finish(replay, replayPrompts, restored);
            finished.Should().Be(expected, point.At);
        }
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: [Shivan], Battlefield: [CardName, "Mountain", "Mountain", "Mountain", "Mountain", "Island"]),
        new Seat()).Facade;

    private static bool IsOffer(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand));

    // Play on until the copy ends at cleanup.
    private static async Task<string> Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var sarkhan = (Creature)facade.Alice.Zones.Battlefield.CardsView.Single(card => card.InstanceId ==
            facade.Alice.Zones.Battlefield.CardsView.Single(c => c is Creature && c.Name == CardName).InstanceId);
        var copied = false;
        while (!copied || sarkhan.Power != 2)
        {
            copied |= sarkhan.Power == 5;
            prompt = await Answer(facade, prompts, prompt);
        }

        return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand? answer = null)
    {
        answer ??= IsOffer(prompt) ? new ChooseYesNoCommand(true)
            : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);
        await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    /// <summary>The Dragon enters, the offer is accepted, and the source is the copy the wording states.</summary>
    private static async Task VerifyCopy(TestGame game, Player controller, Permanent source)
    {
        game.Script(controller).QueueYesNo(true);
        await game.EnterAsync(controller, Shivan);
        await game.ResolveAsync();

        var copy = (Creature)source;
        ShouldBeShivan(copy);
        CardNames.Current(copy).Display.Should().Be(CardName);
        copy.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
    }

    private sealed class EntryBecomeCopyGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Copying Fixture", "", 2, 4);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
            return VerifyCopy(game, game.Alice, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyCopy(game, table.You, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("a Dragon", "a Dinosaur", StringComparison.Ordinal);
            yield return line.Replace("you control", "an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("its name is Sarkhan^ Soul Aflame and ", "", StringComparison.Ordinal);
            yield return line.Replace(" and it's legendary in addition to its other types", "", StringComparison.Ordinal);
            yield return line.Replace("you may ", "", StringComparison.Ordinal);
        }
    }
}
