using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.BotReplay;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class FixedDrawReplacementInAGameTests(ITestOutputHelper output)
{
    private const string Imp = "Stinkweed Imp";
    private static readonly string[] Library =
        ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite", "Grizzly Bears"];

    [Theory]
    // Existing family citations.
    [InlineData("Concentrate", 3)]
    [InlineData("Counsel of the Soratami", 2)]
    [InlineData("Divination", 2)]
    [InlineData("Harmonize", 3)]
    [InlineData("Jace's Ingenuity", 3)]
    [InlineData("Quick Study", 2)]
    [InlineData("Reach Through Mists", 1)]
    [InlineData("Tidings", 4)]
    [InlineData("Weave Fate", 2)]
    // Independent draw citations.
    [InlineData("Consider", 1)]
    [InlineData("Curate", 1)]
    [InlineData("False Dawn", 1)]
    [InlineData("Of One Mind", 2)]
    [InlineData("Opt", 1)]
    [InlineData("Pearl of Wisdom", 2)]
    [InlineData("Thought Scour", 1, "player")]
    [InlineData("Treasure Cruise", 3)]
    // Castable lines awaiting the family proof.
    [InlineData("Afflict", 1, "creature")]
    [InlineData("Aggressive Urge", 1, "creature")]
    [InlineData("Befuddle", 1, "creature")]
    [InlineData("Bewilder", 1, "creature")]
    [InlineData("Boon of the Wish-Giver", 4)]
    [InlineData("Defiant Strike", 1, "creature")]
    [InlineData("Fleeting Distraction", 1, "creature")]
    [InlineData("Hieroglyphic Illumination", 2)]
    [InlineData("Lórien Revealed", 3)]
    [InlineData("Rebellious Strike", 1, "creature")]
    [InlineData("Shocking Grasp", 1, "creature")]
    [InlineData("Sugar Rush", 1, "creature")]
    [InlineData("Thoughtcast", 2)]
    [InlineData("Peek", 1, "player")]
    public async Task NamedSpell_OffersDredgeThenContinuesItsDrawInstruction(string name, int count, string? targetKind = null)
    {
        using var game = NewGame();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = SpellLines.InHandWithItsMana(game, row);
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        var targets = targetKind switch
        {
            "player" => new object[] { game.Bob },
            "creature" => [game.Place(game.Bob, "Grizzly Bears")],
            _ => [],
        };
        OtherLines.Answer(game, row);
        if (name == "Opt") game.Script(game.Alice).QueueScryDecision(new([], [top[0]]));
        if (name == "Consider") game.Script(game.Alice).QueueSurveilDecision(new([], [top[0]]));
        if (name == "Curate") game.Script(game.Alice).QueueSurveilDecision(new([], top[..2]));
        if (name == "Treasure Cruise") game.Script(game.Alice).QueueChoice(_ => []);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.CastAsync(game.Alice, card, targets)).Should().BeTrue(name);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        output.WriteLine($"{name}: {spell.Program?.Origin.Route}, {spell.Program?.Origin.Face?.Printed.Name}");
        drawn.Should().BeEmpty();
        await game.ResolveAsync();

        AssertDredged(game.Alice, imp, top, drawn, count - 1);
        DredgePrompts(log).Select(e => e.Decision.For).Should().Equal(game.Alice);
        game.Bob.CardsDrawnThisTurn.Should().Be(0);
        game.Bob.Zones.Library.Count.Should().Be(Library.Length - (name == "Thought Scour" ? 2 : 0));
        SpellLines.HasResolved(game, card, row);
    }

    [Theory]
    [InlineData("Divination")]
    [InlineData("Courier's Capsule")]
    public async Task DrawTwo_WaitsForDredgeBeforeMovingAnyCard(string name)
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        if (name == "Divination") await Cast(game, game.Alice, name);
        else
        {
            var rock = (Permanent)game.Place(game.Alice, name);
            await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Alice, rock, "{1}{U}", 2);
        }
        var deferred = new DeferredDredge();
        game.SetAgent(game.Alice, deferred);
        var log = Watch(game);

        var resolving = game.ResolveAsync();
        try
        {
            (await Task.WhenAny(resolving, deferred.Asked.Task)).Should().BeSameAs(deferred.Asked.Task);
            (await deferred.Asked.Task).Should().Be(Imp);
            resolving.IsCompleted.Should().BeFalse();
            game.Alice.Zones.Library.GetCards().Should().Equal(top);
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(imp);
            drawn.Should().BeEmpty();
        }
        finally
        {
            deferred.Answer.TrySetResult(true);
            await resolving;
        }

        AssertDredged(game.Alice, imp, top, drawn, 1);
        DredgePrompts(log).Select(e => e.Decision.For).Should().Equal(game.Alice);
    }

    [Fact]
    public async Task Divination_DecliningTheFirstDrawStillOffersDredgeOnTheSecond()
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        await Cast(game, game.Alice, "Divination");
        await game.ResolveAsync();

        DredgePrompts(log).Select(e => e.Answer).Should().Equal(false, true);
        drawn.Select(e => e.Card).Should().Equal(top[0]);
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(top.Skip(1).Take(5));
        game.Alice.Zones.Hand.GetCards().Should().Equal(top[0], imp);
        game.Alice.Zones.Library.GetCards().Should().Equal(top.Skip(6));
    }

    [Fact]
    public async Task Divination_WithOnlyFourCardsDoesNotOfferDredge()
    {
        using var game = new TestGame(alice: new(Deck: Library[..4]));
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        await Cast(game, game.Alice, "Divination");
        await game.ResolveAsync();

        DredgePrompts(log).Should().BeEmpty();
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(imp);
        drawn.Select(e => e.Card).Should().Equal(top.Take(2));
        game.Alice.Zones.Library.GetCards().Should().Equal(top.Skip(2));
    }

    [Fact]
    public async Task Divination_LetsTheAffectedPlayerOrderTwoEligibleReplacements()
    {
        using var game = NewGame();
        var first = PutImp(game, game.Alice);
        var second = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        game.Script(game.Alice).QueueReplacementOrder(1);
        game.Script(game.Alice).QueueYesNo(true);
        await Cast(game, game.Alice, "Divination");
        await game.ResolveAsync();

        game.Script(game.Alice).ReplacementOrdersAsked.Should().ContainSingle();
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(first);
        DredgePrompts(log).Select(e => e.Decision.For).Should().Equal(game.Alice);
        AssertDredged(game.Alice, second, top, drawn, 1);
    }

    [Fact]
    public async Task NonOwnerCastingFromExile_GetsTheOnlyDredgeChoice()
    {
        using var game = NewGame();
        var spell = game.Place(game.Alice, "Divination", ZoneType.Exile);
        ExilePlayPermission.Grant(spell, game.Bob, PermittedCastPrice.ItsManaCost);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "2U");
        var ownersImp = PutImp(game, game.Alice);
        var castersImp = PutImp(game, game.Bob);
        var top = game.Bob.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        game.Script(game.Bob).QueueYesNo(true);

        var payment = new RuntimeExileCastAltCostProbe().CandidatesFor(spell, game.Bob, game.Context(game.Bob)).Single();
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(spell, [], AlternativeCost: payment))).Should().BeTrue();
        await game.ResolveAsync();

        AssertDredged(game.Bob, castersImp, top, drawn, 1);
        DredgePrompts(log).Select(e => e.Decision.For).Should().Equal(game.Bob);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain([spell, ownersImp]);
        game.Carol.Zones.Library.Count.Should().Be(Library.Length);
    }

    [Fact]
    public async Task Reverberate_CopyOffersDredgeToTheCopyController()
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Bob);
        var top = game.Bob.Zones.Library.GetCards().ToArray();
        var originalTop = game.Alice.Zones.Library.GetCards().Take(2).ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        await Cast(game, game.Alice, "Divination");
        var original = (ISpell)game.Services.Stack.Top!;
        await Cast(game, game.Bob, "Reverberate", original);
        game.Script(game.Bob).QueueYesNo(true);
        await game.ResolveAsync();

        AssertDredged(game.Bob, imp, top, drawn.Where(e => e.Player == game.Bob), 1);
        drawn.Select(e => e.Card).Should().Equal([top[5], .. originalTop]);
        DredgePrompts(log).Select(e => e.Decision.For).Should().Equal(game.Bob);
        game.Carol.Zones.Library.Count.Should().Be(Library.Length);
    }

    [Theory]
    [InlineData("Aggressive Urge")]
    [InlineData("Defiant Strike")]
    [InlineData("Might of the Meek")]
    public async Task ACantripWithNoLegalTargetDoesNotOfferDredgeOrDraw(string name)
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Alice);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        await Cast(game, game.Alice, name, target);
        await Cast(game, game.Bob, "Lightning Bolt", target);
        await game.ResolveAsync();

        DredgePrompts(log).Should().BeEmpty();
        drawn.Should().BeEmpty();
        game.Alice.Zones.Library.Count.Should().Be(Library.Length);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(imp);
    }

    [Theory]
    [InlineData("Acrobatic Maneuver", "2W", ZoneType.Battlefield)]
    [InlineData("Repeal", "2U", ZoneType.Hand)]
    [InlineData("Cleansing Wildfire", "1R", ZoneType.Graveyard)]
    [InlineData("Might of the Meek", "R", ZoneType.Battlefield)]
    [InlineData("Fire // Ice", "1U", ZoneType.Battlefield)]
    public async Task ACantripFinishesItsTargetInstructionBeforeOfferingDredge(string name, string mana, ZoneType expectedZone)
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var target = (Permanent)(name == "Cleansing Wildfire"
            ? game.Place(game.Bob, "Forest")
            : game.Place(game.Alice, "Grizzly Bears"));
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        if (name == "Repeal") game.Script(game.Alice).QueueX(2);
        if (name == "Cleansing Wildfire") game.Script(game.Bob).QueueYesNo(false);
        if (name == "Might of the Meek") game.Place(game.Alice, "Heartfire Hero");
        game.AddMana(game.Alice, mana);
        var original = target.Ref;
        var drawn = game.Record<CardDrawnEvent>();
        if (name == "Fire // Ice")
        {
            var ice = new SplitCardCastCost(SplitCards.For(card)!, fused: false);
            game.Script(game.Alice).QueueTargets([target]);
            (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: ice))).Should().BeTrue();
        }
        else
        {
            (await game.CastAsync(game.Alice, card, target)).Should().BeTrue();
        }
        var deferred = new DeferredDredge();
        game.SetAgent(game.Alice, deferred);

        var resolving = game.ResolveAsync();
        try
        {
            (await Task.WhenAny(resolving, deferred.Asked.Task)).Should().BeSameAs(deferred.Asked.Task);
            target.Zone.Should().Be(expectedZone);
            if (name == "Might of the Meek")
            {
                var buffed = target.ActiveEffects!.Compute(target);
                buffed.Keywords.Should().Contain("Trample");
                Assert.IsAssignableFrom<Creature>(target).GetPower().Should().Be(3);
            }
            else if (name == "Fire // Ice") target.IsTapped.Should().BeTrue();
            else target.Ref.Should().NotBe(original);
            game.Alice.Zones.Library.GetCards().Should().Equal(top);
        }
        finally
        {
            deferred.Answer.TrySetResult(true);
            await resolving;
        }

        drawn.Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().Contain(imp);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(top.Take(5));
        game.Alice.Zones.Library.GetCards().Should().Equal(top.Skip(5));
    }

    [Theory]
    [InlineData("Remand", ZoneType.Hand)]
    [InlineData("Contradict", ZoneType.Graveyard)]
    public async Task ACounterCantripCountersItsTargetBeforeDredging(string name, ZoneType destination)
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var drawn = game.Record<CardDrawnEvent>();
        await Cast(game, game.Alice, name, game.Services.Stack.Top!);
        var deferred = new DeferredDredge();
        game.SetAgent(game.Alice, deferred);

        var resolving = game.ResolveAsync();
        try
        {
            (await Task.WhenAny(resolving, deferred.Asked.Task)).Should().BeSameAs(deferred.Asked.Task);
            bolt.Zone.Should().Be(destination);
            drawn.Should().BeEmpty();
        }
        finally
        {
            deferred.Answer.TrySetResult(true);
            await resolving;
        }

        AssertDredged(game.Alice, imp, top, drawn, 0);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ABotSeatAnswersTheDredgeOfEachDraw()
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Alice);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        await Cast(game, game.Alice, "Divination");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default")));
        var log = Watch(game);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        var answers = DredgePrompts(log).ToArray();
        answers.Should().NotBeEmpty();
        answers.Select(e => e.Decision.For).Should().OnlyContain(p => p == game.Alice);
        var accepted = answers.Count(e => e.Answer is true);
        // The Imp leaves the graveyard with the first yes, and each of the two draws asks at most once.
        accepted.Should().BeLessThanOrEqualTo(1);
        (accepted == 1 || answers.Length == 2).Should().BeTrue();
        drawn.Should().HaveCount(2 - accepted);
        game.Alice.Zones.Library.Count.Should().Be(top.Length - (accepted * 5) - (2 - accepted));
        game.Alice.Zones.Hand.GetCards().Contains(imp).Should().Be(accepted == 1);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 707.10: a named definition, like a template, draws for the copy's controller.
    [Theory]
    [InlineData("Cleansing Wildfire", "Forest")]
    [InlineData("Might of the Meek", "Grizzly Bears")]
    public async Task ReverberateCopyOfANamedCantrip_DredgesForTheCopyController(string name, string targetName)
    {
        using var game = NewGame();
        var imp = PutImp(game, game.Bob);
        var top = game.Bob.Zones.Library.GetCards().ToArray();
        var target = game.Place(game.Carol, targetName);
        var drawn = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        game.Script(game.Carol).QueueYesNo(false);
        await Cast(game, game.Alice, name, target);
        await Cast(game, game.Bob, "Reverberate", (ISpell)game.Services.Stack.Top!);
        game.Script(game.Bob).QueueTargets([target]); // the copy keeps the target
        game.Script(game.Bob).QueueYesNo(true);
        await game.ResolveAsync();

        DredgePrompts(log).Select(e => e.Decision.For).Should().Equal(game.Bob);
        drawn.Where(e => e.Player == game.Bob).Should().BeEmpty();
        game.Bob.Zones.Library.GetCards().Should().Equal(top.Skip(5));
    }

    // CR 104.3a, 800.4a: the caster concedes while its first draw waits for an answer; nobody else draws.
    [Fact]
    public async Task ACasterWhoConcedesDuringTheDredgeQuestionLeavesWithoutStallingTheGame()
    {
        using var game = NewGame();
        PutImp(game, game.Alice);
        var drawn = game.Record<CardDrawnEvent>();
        await Cast(game, game.Alice, "Divination");
        var deferred = new DeferredDredge();
        game.SetAgent(game.Alice, deferred);
        var resolving = game.ResolveAsync();
        (await Task.WhenAny(resolving, deferred.Asked.Task)).Should().BeSameAs(deferred.Asked.Task);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        deferred.Answer.TrySetResult(false);
        await resolving.WaitAsync(HangGuard.Bound);

        // The engine carries out the departure at the next check, after the instruction is finished.
        drawn.Select(e => e.Player).Should().Equal(game.Alice, game.Alice);
        game.Alice.HasLost.Should().BeTrue();
        game.Bob.Zones.Library.Count.Should().Be(Library.Length);
        game.Carol.Zones.Library.Count.Should().Be(Library.Length);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGameWithDredgeReplaysTheSameDrawAndDeparture(bool oneSeatConcedes)
    {
        var decisions = new List<BotDecisionRecord>();
        var departures = new List<DepartureInput>();
        string liveState;
        string[] liveLog;
        string[] liveEvents;
        using (DeterministicIdScope.Push(new DeterministicIdSource(5989)))
        using (var live = NewGame())
        {
            var imp = PutImp(live, live.Alice);
            var top = live.Alice.Zones.Library.GetCards().ToArray();
            await Cast(live, live.Alice, "Divination");
            var drawn = live.Record<CardDrawnEvent>();
            var log = Watch(live);
            live.Game.RecordDeparture = departures.Add;
            // Both replay agents answer intent-only optional prompts by policy (#5188).
            live.SetAgent(live.Alice, new RecordingPlayerAgent(live.Script(live.Alice), entry =>
            {
                decisions.Add(entry);
                return Task.CompletedTask;
            }));
            if (oneSeatConcedes) _ = live.Game.ConcedeWhenNextChecked(live.Carol);

            await live.ResolveAsync();

            AssertDredged(live.Alice, imp, top, drawn, 1);
            DredgePrompts(log).Should().ContainSingle();
            live.Carol.HasLost.Should().Be(oneSeatConcedes);
            departures.Should().HaveCount(oneSeatConcedes ? 1 : 0);
            liveState = Fingerprint(live.Game);
            liveLog = log.Lines.ToArray();
            liveEvents = Draws(drawn);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5989));
        using var replay = NewGame();
        PutImp(replay, replay.Alice);
        await Cast(replay, replay.Alice, "Divination");
        var replayDrawn = replay.Record<CardDrawnEvent>();
        var replayLog = Watch(replay);
        var agent = new ScriptedPlayerAgent(decisions);
        replay.SetAgent(replay.Alice, agent);
        if (oneSeatConcedes)
        {
            var departure = departures.Single();
            replay.Game.ReplayDeparture = (point, order) =>
            {
                if (point != departure.Point || order != departure.Order) return 0;
                _ = replay.Game.QueueDeparture(replay.Players[departure.Seat], departure.Reason);
                return 1;
            };
        }
        await replay.ResolveAsync();

        agent.Consumed.Should().Be(decisions.Count);
        replay.Carol.HasLost.Should().Be(oneSeatConcedes);
        replayLog.Lines.Should().Equal(liveLog);
        Draws(replayDrawn).Should().Equal(liveEvents);
        Fingerprint(replay.Game).Should().Be(liveState);
    }

    [Fact]
    public async Task AResolvingCopyDredgesInTheForkWithoutMutatingTheLiveGame()
    {
        using var live = NewGame();
        var imp = PutImp(live, live.Bob);
        var top = live.Bob.Zones.Library.GetCards().ToArray();
        await Cast(live, live.Alice, "Divination");
        await Cast(live, live.Bob, "Reverberate", live.Services.Stack.Top!);
        await live.Services.Resolver.ResolveTopAsync(live.Services.Stack, live.Script, live.Context());
        Assert.True(Assert.IsType<Spell>(live.Services.Stack.Top).IsCopy);
        var pending = Fingerprint(live.Game);
        var liveDrawn = live.Record<CardDrawnEvent>();
        var fork = SandboxGame.From(live.Players, new GameRandom(1), player =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            if (player.Name == live.Bob.Name) script.QueueYesNo(true);
            return script;
        }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkDrawn = new List<CardDrawnEvent>();
        fork.Bus.Subscribe<CardDrawnEvent>(forkDrawn.Add);
        var forkLog = new DecisionLog();
        forkLog.Attach(fork.Game);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        var forkCaster = fork.State.PlayerFor(live.Bob);
        AssertDredged(forkCaster, (Card)fork.State.CardMap[imp.InstanceId],
            top.Select(c => fork.State.CardMap[c.InstanceId]).ToArray(),
            forkDrawn.Where(e => e.Player == forkCaster), 1);
        DredgePrompts(forkLog).Select(e => e.Decision.For).Should().Equal(forkCaster);
        Fingerprint(live.Game).Should().Be(pending);
        liveDrawn.Should().BeEmpty();

        live.Script(live.Bob).QueueYesNo(true);
        await live.ResolveAsync();

        Draws(forkDrawn).Should().Equal(Draws(liveDrawn));
        Fingerprint(fork.Game).Should().Be(Fingerprint(live.Game));
    }

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static string[] Draws(IEnumerable<CardDrawnEvent> events) =>
        events.Select(e => $"{e.Player.Name}: {e.Card.Name}").ToArray();

    private static TestGame NewGame() => new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    private static Card PutImp(TestGame game, Player player)
    {
        var before = game.Services.Replacements.Registered<DrawCardIntent>().Count;
        var imp = game.Place(player, Imp, ZoneType.Graveyard);
        game.Services.Replacements.Registered<DrawCardIntent>().Should().HaveCount(before + 1);
        return imp;
    }

    private static async Task Cast(TestGame game, Player player, string name, params object[] targets)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        game.AddMana(player, SpellLines.Mana(row.ManaCost));
        (await game.CastAsync(player, card, targets)).Should().BeTrue(name);
    }

    private static void AssertDredged(Player player, Card imp, ICard[] top, IEnumerable<CardDrawnEvent> drawn, int actual)
    {
        player.Zones.Graveyard.GetCards().Should().Contain(top.Take(5));
        player.Zones.Hand.GetCards().Should().Equal([imp, .. top.Skip(5).Take(actual)]);
        player.Zones.Library.GetCards().Should().Equal(top.Skip(5 + actual));
        player.CardsDrawnThisTurn.Should().Be(actual);
        drawn.Select(e => (e.Player, e.Card)).Should().Equal(top.Skip(5).Take(actual).Select(card => (player, card)));
    }

    private static DecisionLog Watch(TestGame game)
    {
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    private static bool IsDredge(Decision decision) =>
        decision is YesNo && decision.Context.SourceName == Imp;

    private static IEnumerable<DecisionLogEntry> DredgePrompts(DecisionLog log) =>
        log.Entries.Where(e => IsDredge(e.Decision));

    private sealed class DeferredDredge : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource<string?> Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult(sourceCardName);
            return Answer.Task.WaitAsync(ct);
        }
    }
}
