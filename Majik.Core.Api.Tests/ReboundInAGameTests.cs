using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.88, 603.7, 608.2g: a resolving hand cast earns one free cast of its new exile object.</summary>
public sealed class ReboundInAGameTests
{
    private const string CardName = "Ephemerate";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNextOwnUpkeepOffersTheCastWithANewTarget(int seats)
    {
        var table = Create(seats);
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, CardName);
        var first = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var second = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var casts = new List<(int Turn, StepStateType Step, bool FromHand)>();
        facade.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is Spells.Spell cast && cast.Card == spell)
                casts.Add((facade.CurrentTurn, facade.CurrentPhase, cast.WasCastFromHand));
        });
        var blinks = new List<ICard>();
        facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.FromZone == ZoneType.Battlefield && e.ToZone == ZoneType.Exile
                && (e.Card == first || e.Card == second)) blinks.Add(e.Card);
        });
        var beforeOffer = new List<(int Turn, Guid Player)>();
        table.Observe = p =>
        {
            if (facade.CurrentPhase == StepStateType.Upkeep && facade.LiveStack.Top is DelayedTriggeredAbility
                && p.LegalActions is not null)
                beforeOffer.Add((facade.CurrentTurn, p.PlayerId));
        };
        table.PreferTargets.Add(first.InstanceId);
        facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card != spell || e.ToZone != ZoneType.Exile) return;
            table.PreferTargets.Clear();
            table.PreferTargets.Add(second.InstanceId);
        });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: seats * 2 + 1);

        Assert.Empty(table.Problems);
        Assert.Equal(new[] { (1, StepStateType.PreCombatMain, true), (seats + 1, StepStateType.Upkeep, false) }, casts);
        Assert.Equal(new[] { first, second }, blinks);
        Assert.Equal(seats, beforeOffer.Count(p => p.Turn == seats + 1));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(table.Alice.Id, Assert.Single(Offers(table)).PlayerId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DecliningOrProhibitingTheCastLeavesTheCardInExile(bool forbidden)
    {
        var table = Create(2, new Seat(Battlefield: forbidden ? ["Drannith Magistrate"] : []));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, CardName);
        table.YesNoAnswer = false;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 5);

        Assert.Empty(table.Problems);
        Assert.Equal(forbidden ? 0 : 1, Offers(table).Count());
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewExileOfTheSameCardCannotBeCast(bool duringMoveNotification)
    {
        var table = Create(2);
        using var facade = table.Facade;
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, CardName);
        ObjectRef? originalExile = null;
        void ExileAgain()
        {
            if (spell.Zone != ZoneType.Exile || originalExile.HasValue) return;
            originalExile = spell.Ref;
            var zones = facade.Game.Services.Zones;
            zones.MoveCard(spell, ZoneType.Exile, ZoneType.Graveyard);
            zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Exile);
        }
        if (duringMoveNotification)
            facade.EventBus.Subscribe<CardMovedEvent>(e =>
            {
                if (e.Card == spell && e.ToZone == ZoneType.Exile) ExileAgain();
            });
        else
            facade.EventBus.Subscribe<StepStartedEvent>(e =>
            {
                if (e.StepType == StepStateType.Upkeep && e.Player == table.Bob) ExileAgain();
            });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 3);

        Assert.Empty(table.Problems);
        Assert.NotNull(originalExile);
        Assert.NotEqual(originalExile.Value, spell.Ref);
        Assert.Empty(Offers(table));
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    [Theory]
    [InlineData("Counterspell")]
    [InlineData("Lightning Bolt")]
    public async Task CounteredOrAllTargetsIllegalDoesNotScheduleRebound(string reply)
    {
        var table = Create(2, new Seat(Hand: [reply], Battlefield: ["Island", "Island", "Mountain"]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, CardName);
        var bear = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var answer = table.In(table.Bob, ZoneType.Hand, reply);
        table.PreferTargets.Add(bear.InstanceId);

        var replied = false;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), _ =>
        {
            if (replied || table.StackCount != 1 || spell.Zone != ZoneType.Stack) return null;
            replied = true;
            return LiveTable.Cast(answer);
        }, maxTurns: 3);

        Assert.Empty(table.Problems);
        Assert.True(replied);
        Assert.Empty(Offers(table));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData("Rebound", ZoneType.Exile, 1)]
    [InlineData("Other exile", ZoneType.Exile, 0)]
    [InlineData("Redirect", ZoneType.Library, 0)]
    [InlineData("Buyback", ZoneType.Hand, 0)]
    public async Task OnlyTheChosenAndCommittedReboundExileRegisters(string selected, ZoneType destination, int waiting)
    {
        using var game = FourSeats();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var card = game.Place(game.Alice, CardName, ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == card && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }, tag: "Other exile"));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == card && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Library }, tag: "Redirect"));
        Assert.True(await game.CastAsync(game.Alice, card, bears));
        // The printed buyback reader is separate. Supply the marker a paid buyback leaves on the spell.
        Assert.IsType<Spells.Spell>(game.Services.Stack.Top).ReturnToHandOnResolution = true;
        var selectedIndex = selected switch { "Rebound" => 0, "Buyback" => 1, "Other exile" => 2, _ => 3 };
        game.Script(game.Alice).QueueReplacementOrder(selectedIndex);

        await game.ResolveAsync();

        var options = Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
        Assert.Equal(4, options.Count);
        Assert.StartsWith(selected, options[selectedIndex]);
        Assert.Equal(destination, card.Zone);
        Assert.Equal(waiting, Delayed(game).Count());
    }

    [Fact]
    public async Task ReboundSelectedFirstCannotRegisterIfItsExileIsRedirected()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, CardName, ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == card && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Library }));
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, card, bears));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Library, card.Zone);
        Assert.Empty(Delayed(game));
    }

    [Fact]
    public async Task TwoRegistrationsOrderTogetherDuringAnAddedTurn()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [CardName, CardName], Battlefield: ["Grizzly Bears", "Plains", "Plains"]),
            new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var spells = table.Alice.Zones.Hand.CardsView.Where(card => card.Name == CardName).ToArray();
        Assert.Equal(2, spells.Length);
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        table.YesNoAnswer = false;
        var orderPrompts = new List<PromptDto>();
        table.OrderAnswer = p => new OrderTriggersCommand(p.TriggerOptions!.Reverse().Select(t => t.TriggerId).ToArray());
        table.Observe = p =>
        {
            if (p.ExpectedKinds.Contains(nameof(OrderTriggersCommand))) orderPrompts.Add(p);
        };
        facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == spells[0] && e.ToZone == ZoneType.Exile)
                facade.Game.Services.ExtraTurns.EnqueueExtraTurn(table.Alice);
        });

        var resolved = new List<ICard>();
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is DelayedTriggeredAbility { Source: ICard source }) resolved.Add(source);
        });
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spells[0]), () => LiveTable.Cast(spells[1])), maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.False(table.BobHadATurn);
        Assert.All(spells, spell => Assert.Equal(ZoneType.Exile, spell.Zone));
        var order = Assert.Single(orderPrompts);
        Assert.Equal(table.Alice.Id, order.PlayerId);
        Assert.Equal(order.TriggerOptions!.Select(t => t.SourceInstanceId), resolved.Select(c => (Guid?)c.InstanceId));
        Assert.Equal(2, Offers(table).Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCasterGetsTheTriggerForACardTheyDoNotOwnUnlessTheyLeave(bool casterLeaves)
    {
        using var game = FourSeats();
        var originalOwner = game.Bob;
        var caster = game.Alice;
        var bears = game.Place(caster, "Grizzly Bears");
        var card = game.Place(caster, CardName, ZoneType.Hand);
        game.AddMana(caster, "W");
        Assert.True(await game.CastAsync(caster, card, bears));
        // Give the resolving card a different owner without changing the caster or its stack list.
        card.ChangeOwner(originalOwner);
        await game.ResolveAsync();
        Assert.Contains(card, originalOwner.Zones.Exile.CardsView);
        Assert.Same(caster, Assert.Single(Delayed(game)).Controller);

        var departure = game.Game.ConcedeWhenNextChecked(casterLeaves ? caster : originalOwner);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        if (casterLeaves)
        {
            Assert.Empty(Delayed(game));
            Assert.Equal(ZoneType.Exile, card.Zone);
        }
        else
        {
            Assert.Single(Delayed(game));
            game.SetTurn(caster, turn: 3);
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Empty(Delayed(game));
            Assert.Empty(game.Script(caster).YesNoAsked);
        }
    }

    [Fact]
    public async Task ForkBeforeUpkeepCopiesTheRegistrationAndCanDeclineIndependently()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Staggershock", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, card, game.Bob));
        await game.ResolveAsync();
        var cast = Assert.Single(Delayed(game));
        var fork = SandboxGame.From(game.Players, new GameRandom(5), _ => new ScriptedAgent
        {
            PlainAnswers = true,
            OtherOptionalAnswer = () => false,
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var cloned = Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.NotSame(cast, cloned);
        Assert.Equal(cast.About.Named[0].Ref, cloned.About.Named[0].Ref);
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.Game.Players[0], 5, StepStateType.Untap);
            fork.Driver.BeginStep(StepStateType.Upkeep);
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.Empty(fork.Game.Services.Triggers.WaitingOrDelayed);
        Assert.Equal(ZoneType.Exile, fork.State.CardMap[card.InstanceId].Zone);
        Assert.Same(cast, Assert.Single(Delayed(game)));
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Equal(20, fork.Game.Players[2].LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Fact]
    public async Task ACopyOfTheFiringNamesTheSameExiledCardAndCanCastItOnlyOnce()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Staggershock", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, card, game.Bob));
        await game.ResolveAsync();
        var firing = Assert.Single(Delayed(game));
        game.SetTurn(game.Alice, turn: 5);
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, game.Alice));
        await CounterAbilityGame.PutPending(game, game.Alice);
        var entry = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableOnStack()));
        Assert.Same(firing, entry.Object);
        OntoTheStack.CopyDelayed(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueTargets([game.Carol]);

        await game.ResolveAsync();

        Assert.Single(game.Script(game.Bob).YesNoAsked);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Empty(Delayed(game));
    }

    [Fact]
    public async Task DisallowCountersTheUpkeepTrigger()
    {
        var table = Create(2, new Seat(Hand: ["Disallow"], Battlefield: ["Island", "Island", "Island"]));
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, CardName);
        var disallow = table.In(table.Bob, ZoneType.Hand, "Disallow");
        var replied = false;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)), _ =>
        {
            if (replied || facade.LiveStack.Top is not DelayedTriggeredAbility) return null;
            replied = true;
            return LiveTable.Cast(disallow);
        }, maxTurns: 5);

        Assert.Empty(table.Problems);
        Assert.True(replied);
        Assert.Empty(Offers(table));
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public async Task ACopyOfTheSpellDoesNotCreateASecondRegistration()
    {
        using var game = FourSeats();
        var card = await ScenarioKit.Cast(game, game.Alice, "Staggershock", "2R", game.Bob);
        await ScenarioKit.CopyAndResolve(game, game.Alice, [game.Bob]);

        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Single(Delayed(game));
    }

    [Fact]
    public async Task TheCastFromExileHasXZeroAndWaitsForAnActualUpkeep()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Blaze", ZoneType.Hand);
        card.AddAbility(new KeywordAbility("Rebound", card, game.Alice));
        game.AddMana(game.Alice, "3R");
        game.Script(game.Alice).QueueX(3);
        var casts = game.Record<SpellCastEvent>();
        Assert.True(await game.CastAsync(game.Alice, card, game.Bob));
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Single(Delayed(game));

        // No upkeep began on this turn. The next upkeep that does begin still offers the card.
        game.SetTurn(game.Alice, StepStateType.Untap, turn: 5);
        await game.BeginStepAsync(StepStateType.Draw);
        Assert.Single(Delayed(game));
        game.SetTurn(game.Alice, StepStateType.Untap, turn: 9);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(new int?[] { 3, 0 }, casts.Select(e => Assert.IsType<Spells.Spell>(e.Spell).ChosenX));
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Empty(Delayed(game));
    }

    /// <summary>CR 702.88b, 601.2f-h: only the mana cost is replaced.</summary>
    [Fact]
    public async Task TheCastFromExileStillPaysTheTaxAndSacrificesACreature()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: Enumerable.Repeat("Plains", 8).ToArray()));
        var card = game.Place(game.Alice, "Altar's Reap", ZoneType.Hand);
        card.AddAbility(new KeywordAbility("Rebound", card, game.Alice));
        var first = game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "1B");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, first.Zone);

        var second = game.Place(game.Alice, "Hill Giant");
        var land = (Permanent)game.Place(game.Alice, "Wastes");
        await game.EnterAsync(game.Bob, "Thalia, Guardian of Thraben");
        game.SetTurn(game.Alice, StepStateType.Untap, turn: 3);
        game.Script(game.Alice).QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.True(land.IsTapped);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Fact]
    public async Task TheRecastChoosesAModeAndTargetsAgain()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Abrade", ZoneType.Hand);
        card.AddAbility(new KeywordAbility("Rebound", card, game.Alice));
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var artifact = game.Place(game.Carol, "Sol Ring");
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueMode(0);
        Assert.True(await game.CastAsync(game.Alice, card, creature));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);

        game.SetTurn(game.Alice, StepStateType.Untap, turn: 5);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([artifact]);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Fact]
    public async Task OneHundredRegisteredObjectsEachOfferOneCast()
    {
        using var game = FourSeats();
        var caster = game.Alice;
        var definition = CardDefinition.Instant("Fixture rebound", "{0}")
            .Spell(_ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build();
        for (var i = 0; i < 100; i++)
        {
            var card = game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
            card.AddAbility(new KeywordAbility("Rebound", card, caster));
            Assert.True(await game.CastAsync(caster, card));
        }
        await game.ResolveAsync();
        Assert.Equal(100, Delayed(game).Count());
        Assert.Equal(100, caster.Zones.Exile.Count);

        game.Script(caster).OtherOptionalAnswer = () => false;
        game.SetTurn(caster, StepStateType.Untap, turn: 5);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(100, game.Script(caster).YesNoAsked.Count);
        Assert.Empty(Delayed(game));
        Assert.Equal(100, caster.Zones.Exile.Count);
    }

    [Fact]
    public async Task ReplayRestoresThePendingOfferAndCanAnswerDifferently()
    {
        var table = Create(2);
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, CardName);
        table.KeepOpeningHands = true;
        GameSnapshot? saved = null;
        table.Observe = p =>
        {
            if (p.YesNoView?.Question == $"Cast {CardName} without paying its mana cost?")
                saved = facade.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)), maxTurns: 3);
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.NotNull(saved);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Create(2).Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(StepStateType.Upkeep, restored.CurrentPhase);
        var exiled = Assert.Single(restored.Alice.Zones.Exile.CardsView, c => c.Name == CardName);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = restored.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await restored.SubmitAsync(new ChooseYesNoCommand(false) { PlayerId = restored.Alice.Id }).WaitAsync(HangGuard.Bound);
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(ZoneType.Exile, exiled.Zone);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task BotTakesAUsefulOfferWithoutMana(string strategy)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Staggershock", ZoneType.Hand);
        Assert.Equal(1, CastJudge.ReboundValue(game.Context(game.Alice), card));
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, card, game.Bob));
        await game.ResolveAsync();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Burn", 1, strategy));
        game.SetTurn(game.Alice, turn: 3);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(0, CastJudge.ReboundValue(game.Context(game.Alice), card));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.True(game.Bob.LifeTotal == 16 || victim.Zone == ZoneType.Graveyard);
    }

    private static TestGame FourSeats() => new(carol: new TestSeat(), dave: new TestSeat());

    private static IEnumerable<DelayedTriggeredAbility> Delayed(TestGame game) =>
        game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
            .Where(ability => ability.Program is TriggerProgram.ReboundProgram);

    private static LiveTable Create(int seats, Seat? opponent = null)
    {
        var alice = new Seat(Hand: [CardName], Battlefield: ["Plains", "Grizzly Bears", "Hill Giant"]);
        return seats == 2 ? LiveTable.Create(alice, opponent ?? new Seat())
            : LiveTable.Create(alice, opponent ?? new Seat(), new Seat(), new Seat());
    }

    private static IEnumerable<PromptDto> Offers(LiveTable table) =>
        table.Prompts.Where(p => p.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))
            && p.YesNoView?.Question == $"Cast {CardName} without paying its mana cost?");
}
