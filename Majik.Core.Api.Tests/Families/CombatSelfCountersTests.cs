using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CombatSelfCountersTests
{
    private const string Patrol = "Stromkirk Patrol";
    private const string Blademaster = "Markov Blademaster";

    private static int Counters(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    private static void AtDamage(TestGame game, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            action();
            return PriorityAction.Pass;
        });

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void OnlyTheCardsWithAllTheirLinesProvedAreAdmitted(int seats)
    {
        string[] completed =
        [
            "Bloodcrazed Neonate", "Erdwal Ripper", "Falkenrath Marauders", "Guild Thief", "Havengul Vampire", "Heirs of Stromkirk", Blademaster,
            "Slith Ascendant", "Slith Bloodletter", "Slith Firewalker", "Slith Predator", "Stromkirk Noble", Patrol,
        ];
        string[] unfinished =
        [
            "Arcbound Slith", "Basim Ibn Ishaq", "Bloodmad Vampire", "Falkenrath Exterminator",
            "Hexgold Slith", "Skullbriar, the Walking Grave", "Slith Strider", "Tenacious Tosk",
        ];
        var pool = EmbeddedCardRepository.Shared;

        CardPlayability.RefusedIn(completed.Concat(unfinished), pool, seats).Select(r => r.Name)
            .Should().BeEquivalentTo(unfinished);
    }

    [Fact]
    public async Task TheNamedCreatureGrowsOnlyWhenItsCombatTriggerResolves()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Patrol)!;
        var line = PrintedLines.Of(row).Single(l => l.Number == 1).RecordText;
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, line);
        reading.Should().NotBeNull();
        family.Uncite(family.Cite(reading!), row).Should().Be(reading);
        family.TryRender(reading!).Should().Be(line);

        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put(Patrol);
        attacker.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Which.Program
            .Should().Be(new TriggerProgram.FrameProgram(TriggeredLineFamily.Frame(reading!)!));

        var damage = game.Record<CombatDamageDealtEvent>();
        var placements = game.Record<CounterAddedEvent>();
        var sawTrigger = false;
        AtDamage(game, () =>
        {
            sawTrigger = true;
            var firing = game.Services.Stack.GetAll().Should().ContainSingle().Which.Should().BeOfType<TriggeredAbility>().Which;
            firing.Source.Should().BeSameAs(attacker);
            firing.TargetRequests.Should().BeEmpty();
            Counters(attacker).Should().Be(0);
        });

        var fight = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker]);

        fight.Refused.Should().BeEmpty();
        sawTrigger.Should().BeTrue();
        damage.Should().ContainSingle().Which.Amount.Should().Be(4);
        placements.Should().ContainSingle().Which.Target.Should().BeSameAs(attacker);
        Counters(attacker).Should().Be(1);
    }

    // CR 510.2, 702.4. Power for the second assignment includes a resolved first-strike trigger.
    [Theory]
    [InlineData(false, false, 2, 3)]
    [InlineData(true, false, 1, 2)]
    [InlineData(false, true, 3, 4)]
    public async Task EachDoubleStrikeHitHasItsOwnTriggerAndPlacement(bool counterFirst, bool replaceOnce,
        int secondDamage, int finishedPower)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put(Blademaster);
        var placements = game.Record<CounterAddedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        if (replaceOnce)
            game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
                (intent, _) => ReferenceEquals(intent.Target, attacker),
                (intent, _) => intent with { Amount = intent.Amount + 1 }, oneShot: true));
        if (counterFirst)
        {
            var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
            game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                var trigger = game.Services.Stack.GetAll().Should().ContainSingle().Which;
                game.AddMana(game.Bob, "1U");
                game.Script(game.Bob).QueueTargets([trigger]);
                return new PriorityAction.CastSpell(counter, []);
            });
        }

        var result = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker]);

        result.Refused.Should().BeEmpty();
        result.Damage.Select(hit => (hit.IsFirstStrike, hit.Amount)).Should().Equal((true, 1), (false, secondDamage));
        firings.Should().HaveCount(2);
        placements.Select(e => e.Amount).Should().Equal(counterFirst ? [1] : [secondDamage - 1, 1]);
        attacker.GetEffectivePower().Should().Be(finishedPower);
        attacker.GetEffectiveToughness().Should().Be(finishedPower);
    }

    [Theory]
    [InlineData("blocked")]
    [InlineData("prevented")]
    [InlineData("planeswalker")]
    [InlineData("battle")]
    [InlineData("noncombat")]
    public async Task OnlyPositiveCombatDamageToAPlayerTriggers(string miss)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        var attacker = Table.Of(game).Put(Patrol);
        var hits = game.Record<CombatDamageDealtEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        if (miss == "noncombat")
        {
            using (game.Game.EnterScope()) Fx.DealDamageFrom(attacker, game.Bob, 4);
            game.Bob.LifeTotal.Should().Be(16);
            await game.ResolveAsync();
        }
        else
        {
            var defender = Table.Of(game).Foe;
            (Permanent Blocker, Permanent Attacker)[] blocks = [];
            switch (miss)
            {
                case "blocked":
                    blocks = [((Permanent)game.Place(defender, "Grizzly Bears"), attacker)];
                    break;
                case "prevented":
                    game.Services.Replacements.Register(new PreventAllCombatDamageShield());
                    break;
                case "planeswalker":
                    game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Place(defender, "Jace Beleren"))]));
                    break;
                case "battle":
                    game.Script(game.Carol).QueueChoice(_ => [defender]);
                    var battle = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
                    game.Script(game.Carol).QueueYesNo(false);
                    game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, battle)]));
                    break;
            }
            if (miss is "planeswalker" or "battle")
                await game.RunTurnAsync(game.Alice);
            else
                (await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], blocks)).Refused.Should().BeEmpty();
        }

        if (miss is "blocked" or "planeswalker" or "battle")
            hits.Should().Contain(hit => hit.Source == attacker && hit.TargetCard != null && hit.Amount == 4);
        else
            hits.Should().BeEmpty();
        hits.Should().NotContain(hit => hit.TargetPlayer != null);
        firings.Select(e => e.Ability.Source).Should().NotContain(attacker);
        Counters(attacker).Should().Be(0);
    }

    /// <summary>CR 120.3b, 120.3g, 702.90b, 702.164c: infect and toxic change what the hit does to the player. It is still
    /// combat damage dealt to them, one hit however much poison it gives.</summary>
    [Fact]
    public async Task AHitWithInfectAndToxicIsStillOneHit()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put(Patrol);
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "Infect"));
        var toxic = AbilityEffects.Gains(attacker, GrantedAbility.Keyword("Toxic", 2), untilEndOfTurn: false);
        game.Services.Effects.Register(toxic);
        var placements = game.Record<CounterAddedEvent>();

        (await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker])).Refused.Should().BeEmpty();

        game.Bob.LifeTotal.Should().Be(20);
        game.Bob.PoisonCounters.Should().Be(6);
        placements.Select(e => (e.Target, e.Amount)).Should().Equal((attacker, 1));
    }

    /// <summary>CR 614.9, 615.1, 120.4: what was dealt, and to whom, decides. Damage moved to a creature is no hit on a
    /// player, damage moved to another player is one, and damage partly prevented is still damage.</summary>
    [Theory]
    [InlineData("creature", 0)]
    [InlineData("other player", 1)]
    [InlineData("all but one prevented", 1)]
    public async Task TheDamageAsDealtDecides(string change, int grown)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        var attacker = Table.Of(game).Put(Patrol);
        var bodyguard = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.Source, attacker) && intent.TargetPlayer == game.Bob,
            (intent, _) => change switch
            {
                "creature" => intent with { TargetPlayer = null, TargetCreature = bodyguard },
                "other player" => intent with { TargetPlayer = game.Carol },
                _ => intent with { Amount = 1 },
            }, oneShot: true));
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        var hit = hits.Should().ContainSingle().Which;
        (hit.TargetPlayer, hit.TargetCard, hit.Amount).Should().Be(change switch
        {
            "creature" => ((Player?)null, (ICard?)bodyguard, 4),
            "other player" => (game.Carol, null, 4),
            _ => (game.Bob, null, 1),
        });
        Counters(attacker).Should().Be(grown);
    }

    /// <summary>CR 603.3, 400.7: a copy of the game carries the waiting firing with its identity, grows its own creature,
    /// and shares nothing with the game it came from.</summary>
    [Fact]
    public async Task ACopyOfTheGameResolvesItsOwnFiringAndLeavesTheLiveCreatureAlone()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put("Falkenrath Marauders");
        var copied = false;
        AtDamage(game, () =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            var fork = SandboxGame.From(game.Players, new GameRandom(6488), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Context().TurnState, game.Services.Cards);
            Task.Run(async () =>
            {
                fork.State.IsComplete.Should().BeTrue();
                var twin = (Permanent)fork.State.CopyOf(attacker);
                var carried = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
                (carried.Id, carried.SourceObject).Should().Be((trigger.Id, trigger.SourceObject));
                using (fork.Driver.Open())
                {
                    fork.Driver.SetPosition(fork.State.PlayerFor(game.Alice), 1, StepStateType.CombatDamage);
                    await fork.Driver.PriorityRoundAsync();
                }
                Counters(twin).Should().Be(2);
            }).GetAwaiter().GetResult();
            Counters(attacker).Should().Be(0);
            copied = true;
        });

        await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker]);

        copied.Should().BeTrue();
        Counters(attacker).Should().Be(2);
    }

    [Fact]
    public async Task TwoAttackersEachGrowAndOneTrampleDamageIsEnoughEvenWithCountersAlreadyOnIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var slith = Table.Of(game).Put("Slith Predator");
        var patrol = Table.Of(game).Put(Patrol);
        CountersService.Add(slith, CounterType.PlusOnePlusOne, 3);
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var placements = game.Record<CounterAddedEvent>();

        var combat = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [slith, patrol], (blocker, slith));

        combat.Refused.Should().BeEmpty();
        combat.DealtBy(slith, blocker).Should().Be(3);
        combat.DealtBy(slith, game.Bob).Should().Be(1);
        combat.DealtBy(patrol, game.Bob).Should().Be(4);
        placements.Select(e => (e.Target, e.Amount)).Should().BeEquivalentTo([(slith, 1), (patrol, 1)]);
        Counters(slith).Should().Be(4);
        Counters(patrol).Should().Be(1);
    }

    [Theory]
    [InlineData("blink")]
    [InlineData("kill")]
    [InlineData("steal")]
    [InlineData("lose before")]
    [InlineData("lose after")]
    [InlineData("defender leaves")]
    public async Task ResolutionUsesTheOriginalObjectAndTheControllerThatTriggered(string change)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        var attacker = Table.Of(game).Put(Patrol);
        var defender = game.Carol;
        var original = attacker.Ref;
        Player? putBy = null;
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == attacker,
            (intent, _) => { putBy = intent.PutBy; return intent; }));
        if (change == "lose before")
            game.Services.Effects.Register(AbilityEffects.LoseAll(attacker));
        else
            AtDamage(game, () =>
            {
                Assert.Same(game.Alice, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Controller);
                switch (change)
                {
                    case "blink":
                        game.Leave(attacker, ZoneType.Exile);
                        game.Services.Zones.MoveCard(attacker, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
                        break;
                    case "kill":
                        game.Leave(attacker, ZoneType.Graveyard);
                        break;
                    case "steal":
                        attacker.ChangeController(game.Bob);
                        break;
                    case "lose after":
                        game.Services.Effects.Register(AbilityEffects.LoseAll(attacker));
                        break;
                    case "defender leaves":
                        _ = game.Game.ConcedeWhenNextChecked(defender);
                        break;
                }
            });

        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        await game.RunTurnAsync(game.Alice);

        hits.Should().ContainSingle().Which.TargetPlayer.Should().BeSameAs(defender);
        hits[0].Amount.Should().Be(4);
        var grows = change is "steal" or "lose after" or "defender leaves";
        Counters(attacker).Should().Be(grows ? 1 : 0);
        putBy.Should().BeSameAs(grows ? game.Alice : null);
        (attacker.Ref == original).Should().Be(change is not ("blink" or "kill"));
    }

    [Theory]
    [InlineData(Patrol, "Solemnity", -1, 0)]
    [InlineData(Patrol, "Doubling Season", 0, 4)]
    [InlineData(Patrol, "Doubling Season", 1, 3)]
    [InlineData("Falkenrath Marauders", "Doubling Season", 0, 6)]
    [InlineData("Falkenrath Marauders", "Doubling Season", 1, 5)]
    public async Task ReplacementsApplyToOnePlacement(string name, string replacement, int order, int amount)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put(name);
        if (order >= 0)
        {
            game.Place(game.Alice, "Hardened Scales");
            game.Script(game.Alice).QueueReplacementOrder(order);
        }
        game.Place(game.Alice, replacement);
        var placements = game.Record<CounterAddedEvent>();

        await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker]);

        placements.Select(e => (e.Target, e.Amount)).Should().Equal(amount == 0 ? [] : [(attacker, amount)]);
        Counters(attacker).Should().Be(amount);
        game.Script(game.Alice).ReplacementOrdersAsked.Should().HaveCount(order < 0 ? 0 : 1);
    }
}
