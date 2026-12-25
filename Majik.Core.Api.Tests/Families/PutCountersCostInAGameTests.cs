using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 602.2b, 601.2h. A marker placed as a cost is already there when a player can respond.</summary>
[Trait("NotAGuard", "plays the printed costs on a fixture while a separate state trigger remains unproved")]
public sealed class PutCountersCostInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        return game;
    }

    // Use the actual printed lines. The incomplete card's factory has different timing.
    private static Permanent Book(TestGame game) =>
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(BookDefinition(), game.Alice));

    internal static CardDefinition BookDefinition()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Mazemind Tome")!;
        var family = new SimpleActivationFamily();
        var frames = PrintedLines.Of(card).Select(line => family.Read(card, line)).OfType<LineReading>()
            .Select(reading => family.From(reading)!).ToArray();
        frames.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        frames[0].Effect.Should().BeOfType<EffectDef.LibraryLook>();
        frames[1].Effect.Should().BeOfType<EffectDef.Draw>();
        var builder = CardDefinition.Artifact("Cost Fixture", "{2}").WithAbility(frames[0]).WithAbility(frames[1]);
        return builder.Build();
    }

    internal static ActivatedAbility Scry(Permanent book) => book.Abilities.OfType<ActivatedAbility>()
        .Single(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.LibraryLook });

    internal static ActivatedAbility Draw(Permanent book) => book.Abilities.OfType<ActivatedAbility>()
        .Single(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.Draw });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CounteringTheActivationLeavesTheFourthPagePaid(int seats)
    {
        using var game = Seats(seats);
        var book = Book(game);
        CountersService.Add(book, CounterType.Page, 3);
        game.AddMana(game.Alice, "2");
        var ability = Draw(book);
        var frame = (ActivatedAbilityDef)ability.Definition!;
        InstalledActivation.Difference(frame, ability).Should().BeNull();
        var withoutPlacement = new ActivatedAbilityDef(Seq.Of(frame.Costs[0], frame.Costs[1]), frame.Targets, frame.Effect, frame.Timing);
        InstalledActivation.Difference(withoutPlacement, ability).Should().NotBeNull("dropping the placement changes the price");
        new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability).Should().BeNull();
        book.Counters.Count(CounterType.Page).Should().Be(3);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        book.IsTapped.Should().BeTrue();
        book.Counters.Count(CounterType.Page).Should().Be(4);
        game.Alice.ManaPool.Total.Should().Be(0);
        game.Alice.Zones.Hand.Count.Should().Be(0);

        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var stack = game.Services.Stack;
            game.Script(game.Bob).QueueTargets([new StackEntry(stack.Top!, stack.TopEntryId!.Value)]);
            return new PriorityAction.CastSpell(counter, []);
        });
        await game.ResolveAsync();
        counter.Zone.Should().Be(ZoneType.Graveyard);
        book.Counters.Count(CounterType.Page).Should().Be(4);
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScryPaysBeforeTheLookAndOnlyOnce(int seats)
    {
        using var game = Seats(seats);
        var book = Book(game);
        game.Place(game.Alice, "Doubling Season");
        var library = game.Alice.Zones.Library.GetCards().ToList();
        var placements = game.Record<CounterAddedEvent>();
        var scry = Scry(book);
        (await game.ActivateAsync(game.Alice, scry)).Should().BeTrue();
        book.Counters.Count(CounterType.Page).Should().Be(1, "the cost is not an effect (CR 614.16)");
        game.Alice.Zones.Library.GetCards().Should().Equal(library);
        await game.ResolveAsync();
        game.Alice.Zones.Library.GetCards().Should().Equal(library.Skip(1).Append(library[0]));
        placements.Should().ContainSingle().Which.Amount.Should().Be(1);
    }

    [Theory]
    [InlineData("tapped")]
    [InlineData("mana")]
    [InlineData("prohibited")]
    public async Task AnUnpayablePartPreventsTheWholePayment(string reason)
    {
        using var game = Seats(3);
        var book = Book(game);
        if (reason == "tapped") book.Tap();
        if (reason == "prohibited") game.Place(game.Bob, "Solemnity");
        game.AddMana(game.Alice, reason == "mana" ? "1" : "2");
        var mana = game.Alice.ManaPool.Total;
        var ability = Draw(book);
        new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability).Should().NotBeNull();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(mana);
        book.IsTapped.Should().Be(reason == "tapped");
        book.Counters.Count(CounterType.Page).Should().Be(0);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreflightAndPaymentUseTheSameCountAndPayer(bool prohibit)
    {
        using var game = Seats(3);
        const string line = "{T}, Put two oil counters on this artifact: Draw a card.";
        var row = new CardEntity { Name = "Fixture", TypeLine = "Artifact", Layout = "normal", OracleText = line };
        var family = new SimpleActivationFamily();
        var card = CardDefinition.Artifact(row.Name, "{2}").WithAbility(family.From(family.Read(row, line)!)!).Build();
        var source = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(card, game.Bob));
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        var change = new LambdaReplacement<CounterAddIntent>(
            (i, _) => i.Target == source && !i.ByEffect && i.PutBy == game.Alice && i.Amount == 2 && i.Type == CounterType.Oil,
            (i, _) => prohibit ? null : i with { Amount = 0 }, prohibition: prohibit, oneShot: true);
        var bus = game.Services.Replacements;
        bus.Register(change);
        var ability = Draw(source);
        var why = new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability);
        (why is not null).Should().Be(prohibit);
        bus.Registered<CounterAddIntent>().Should().Contain(change);
        var placements = game.Record<CounterAddedEvent>();
        (await game.ActivateAsync(game.Alice, ability)).Should().Be(!prohibit, "CR 118.3, 118.11");
        source.IsTapped.Should().Be(!prohibit);
        placements.Should().BeEmpty();
        if (prohibit) return;
        bus.Registered<CounterAddIntent>().Should().NotContain(change);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public async Task CopyingTheSourceRebindsThePaymentAndCopyingTheActivationPaysNothing()
    {
        using var game = Seats(3);
        var book = Book(game);
        CountersService.Add(book, CounterType.Page, 3);
        Permanent copy;
        using (game.Game.EnterScope()) copy = TokenFactory.CreateCopies(book, game.Alice, zones: game.Services.Zones).Single();
        game.AddMana(game.Alice, "2");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        (await game.ActivateAsync(game.Alice, Draw(copy))).Should().BeTrue();
        OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!, game.Bob, game.Services.EventBus);
        await game.ResolveAsync();
        copy.Counters.Count(CounterType.Page).Should().Be(1);
        book.Counters.Count(CounterType.Page).Should().Be(3);
        book.IsTapped.Should().BeFalse();
        game.Alice.Zones.Hand.Count.Should().Be(1);
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public async Task LeavingAndReturningDoesNotRepeatTheCostWhenTheDrawResolves()
    {
        using var game = Seats(2);
        var book = Book(game);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Draw(book))).Should().BeTrue();
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(book, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(book, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(1);
        book.Counters.Count(CounterType.Page).Should().Be(0);
    }

    [Fact]
    public async Task NestedForksPayOnTheirOwnSourceAndBus()
    {
        using var game = Seats(2);
        var book = Book(game);
        game.AddMana(game.Alice, "2");
        var first = Fork(game.Game);
        var second = Fork(first.Game);
        first.State.IsComplete.Should().BeTrue();
        second.State.IsComplete.Should().BeTrue();
        var there = (Permanent)first.State.CardMap[book.InstanceId];
        var nested = (Permanent)second.State.CardMap[book.InstanceId];
        game.Place(game.Bob, "Solemnity");
        using (second.Driver.Open())
        {
            var you = second.Game.Players[0];
            second.Driver.SetPosition(you, 1, StepStateType.PreCombatMain);
            (await second.Driver.ActAsync(you, new PriorityAction.ActivateAbility(Draw(nested), []))).Should().BeTrue();
            await second.Driver.PriorityRoundAsync();
            you.Zones.Hand.Count.Should().Be(1);
        }
        nested.Counters.Count(CounterType.Page).Should().Be(1);
        there.Counters.Count(CounterType.Page).Should().Be(0);
        book.Counters.Count(CounterType.Page).Should().Be(0);
        (await game.ActivateAsync(game.Alice, Draw(book))).Should().BeFalse();
    }

    // CR 614.5, 616.1. Either order is legal and each effect is spent just once.
    internal static void RegisterOneShots(ReplacementBus bus, Permanent book)
    {
        foreach (var change in new Func<int, int>[] { n => n + 1, n => n * 2 })
            bus.Register(new LambdaReplacement<CounterAddIntent>(
                (i, _) => i.Target == book && i.Type == CounterType.Page,
                (i, _) => i with { Amount = change(i.Amount) }, oneShot: true));
    }

    [Theory]
    [InlineData("prohibited")]
    [InlineData("left")]
    [InlineData("returned")]
    [InlineData("ordering")]
    [InlineData("prohibited during ordering")]
    public async Task LosingThePlacementDuringPaymentReversesTheEarlierParts(string when)
    {
        using var game = Seats(3);
        var book = Book(game);
        var original = book.Ref;
        game.AddMana(game.Alice, "2");
        var bus = game.Services.Replacements;
        var placements = game.Record<CounterAddedEvent>();
        var interrupted = false;

        void Interrupt()
        {
            interrupted = true;
            if (when is "prohibited" or "prohibited during ordering")
            {
                bus.Register(new LambdaReplacement<CounterAddIntent>(
                    (i, _) => i.Target == book, (i, _) => null, prohibition: true));
                return;
            }
            game.Services.Zones.MoveCard(book, ZoneType.Battlefield, ZoneType.Exile);
            if (when != "left")
                game.Services.Zones.MoveCard(book, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        if (when is "ordering" or "prohibited during ordering")
        {
            RegisterOneShots(bus, book);
            bus.OrderChooser = (_, _) => { Interrupt(); return 0; };
        }
        else game.Services.EventBus.Subscribe<PermanentTappedEvent>(e =>
        {
            if (e.Permanent == book) Interrupt();
        });

        // CR 400.7, 601.2h, 602.2b, 734.1. The locked price needs the original permanent.
        var paid = await game.ActivateAsync(game.Alice, Draw(book));
        interrupted.Should().BeTrue();
        paid.Should().BeFalse();
        placements.Should().BeEmpty();
        book.Zone.Should().Be(ZoneType.Battlefield);
        book.Ref.Should().Be(original);
        book.IsTapped.Should().BeFalse();
        book.Counters.Count(CounterType.Page).Should().Be(0);
        game.Alice.ManaPool.Total.Should().Be(2);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        if (when is "ordering" or "prohibited during ordering")
            bus.Registered<CounterAddIntent>().Count(effect => effect.OneShot).Should().Be(2);
    }

    [Fact]
    public async Task ControlChangingAfterTheTapChangesWhoOrdersButNotWhoPaysOrDraws()
    {
        using var game = Seats(3);
        var book = Book(game);
        game.AddMana(game.Alice, "2");
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e =>
        {
            if (e.Permanent == book) game.Services.Effects.Register(ControlEffects.Gain(book, game.Bob));
        });
        // CR 614.16, 616.1. Only after the first replacement can Doubling Season apply.
        game.Place(game.Bob, "Doubling Season");
        var bus = game.Services.Replacements;
        foreach (var change in new[] { CounterAmountChange.PlusOne, CounterAmountChange.Twice })
            bus.Register(new ConditionalCounterAmountReplacement<CounterAddIntent>(
                book, change, i => i.Target == book && i.PutBy == game.Alice));
        var asked = new List<Guid>();
        bus.OrderChooser = (player, _) => { asked.Add(player.Id); return 0; };
        var placements = game.Record<CounterAddedEvent>();

        (await game.ActivateAsync(game.Alice, Draw(book))).Should().BeTrue();
        book.Controller.Should().BeSameAs(game.Bob);
        asked.Should().NotBeEmpty().And.OnlyContain(id => id == game.Bob.Id);
        placements.Should().ContainSingle().Which.Amount.Should().Be(8);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(1);
        game.Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheNewControllerChoosesTheOrderWhenControlChangesAtThePrompt(bool departure)
    {
        using var game = Seats(4);
        var book = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(BookDefinition(), game.Bob));
        var keeper = game.Place(game.Carol, "Ornithopter");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(book, game.Alice, keeper));
        var bus = game.Services.Replacements;
        RegisterOneShots(bus, book);
        var asked = new List<Guid>();
        bus.OrderChooser = (player, _) =>
        {
            asked.Add(player.Id);
            if (player == game.Alice && asked.Count == 1)
            {
                if (departure) game.Game.Leave(game.Carol, LeaveReason.Conceded);
                else game.Services.Effects.Register(ControlEffects.Gain(book, game.Bob));
                return 0;
            }
            return 1;
        };
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Draw(book))).Should().BeTrue();
        asked.Should().Equal(game.Alice.Id, game.Bob.Id);
        book.Counters.Count(CounterType.Page).Should().Be(3);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(1);
    }

    internal static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    [Fact]
    public async Task APendingActivationIsReportedAsUnsupportedByTheFork()
    {
        using var game = Seats(2);
        var book = Book(game);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Draw(book))).Should().BeTrue();
        var fork = Fork(game.Game);
        var issue = new StackCopyIssue(0, game.Services.Stack.GetEntryIds().Single(),
            StackCopyKind.Activation, StackCopyReason.UnsupportedActivation);
        foreach (var copy in new[] { fork, Fork(fork.Game) })
        {
            copy.State.StackCopyIssues.Should().Equal(issue);
            Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);
            var paid = (Permanent)copy.State.CardMap[book.InstanceId];
            paid.IsTapped.Should().BeTrue();
            paid.Counters.Count(CounterType.Page).Should().Be(1);
        }
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public void EachOfferChecksOnlyItsOwnPlacement()
    {
        using var game = Seats(2);
        var books = Enumerable.Range(0, 100).Select(_ => Book(game)).ToList();
        for (var i = 0; i < 200; i++) game.Place(game.Alice, "Ornithopter");
        game.AddMana(game.Alice, "2");
        var intents = new List<CounterAddIntent>();
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (i, _) => { intents.Add(i); return false; }, (i, _) => i));
        var offers = new OfferDryRun(game.Context(game.Alice), game.Services.Effects);
        foreach (var book in books) offers.WhyNotActivate(Draw(book)).Should().BeNull();

        intents.GroupBy(i => i.Target).Should().HaveCount(100).And.OnlyContain(group => group.Count() <= 5);
        intents.Should().OnlyContain(i => !i.ByEffect && i.PutBy == game.Alice && i.Amount == 1);
        books.Should().OnlyContain(book => book.Counters.Count(CounterType.Page) == 0);
    }
}
