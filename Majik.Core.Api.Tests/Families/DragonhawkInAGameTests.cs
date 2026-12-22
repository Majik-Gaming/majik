using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "At the beginning of your next end step, [source] deals N damage to each opponent for each of those cards that are
/// still exiled" (CR 603.7, 603.7c, 603.7e, 400.7, 608.2h), played with Dragonhawk, Fate's Tempest.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DragonhawkInAGameTests
{
    private const string Name = "Dragonhawk, Fate's Tempest";

    private static readonly string[] Cards =
        ["Forest", "Grizzly Bears", "Lightning Bolt", "Mountain", "Island", "Swamp", "Plains", "Mind Stone"];

    private static TestSeat Seat() => new(Deck: Cards);

    private static TestGame FourSeats() => new(Seat(), Seat(), Seat(), dave: Seat());

    private static Card Creature(TestGame game, Player owner, int power, int toughness) =>
        game.Place(owner, new Creature($"Body {power}/{toughness}", "", power, toughness));

    private static Permanent Enter(TestGame game, Player owner) => (Permanent)game.Enter(owner, Name);

    private static List<Card> Exiled(Player player) => player.Zones.Exile.GetCards().OfType<Card>().ToList();

    private static List<int> Life(TestGame game) => game.Players.Select(player => player.LifeTotal).ToList();

    private static List<DamageDealtEvent> Damage(TestGame game) => game.Record<DamageDealtEvent>();

    private static bool Held(Card card, Player player) => ReferenceEquals(card.RuntimeExileCastAllowedCaster, player);

    private static async Task Attack(TestGame game, Player controller, Player defender, Permanent attacker)
    {
        using var scope = game.Game.EnterScope();
        var script = game.Script(controller);
        script.QueueAttackers(new CombatPlan([new(attacker, defender)]));
        var request = new AttackRequest(controller, [attacker], game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
        var context = new DeclarationContext(controller, script, game.Context(controller),
            game.Services.Effects, game.Services.EventBus);
        var proposal = await AttackDeclaring.RunAsync(request, context, default);
        AttackDeclaring.Commit(proposal, game.Game.BeginCombat(controller), context);
    }

    private static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(active));
    }

    /// <summary>The end step of <paramref name="player"/>'s turn begins and is played out.</summary>
    private static async Task EndStep(TestGame game, Player player, int turn = 1)
    {
        game.SetTurn(player, StepStateType.PostCombatMain, turn);
        await game.BeginStepAsync(StepStateType.End);
    }

    private static async Task PutTheDelayedTriggerOnTheStack(TestGame game)
    {
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        using var scope = game.Game.EnterScope();
        game.Services.EventBus.Publish(new Events.StepStartedEvent(StepStateType.End, game.Alice));
        await Announce(game, game.Alice);
        game.Services.Stack.Count.Should().Be(1);
    }

    [Fact]
    public async Task EnteringBesideABigAndASmallCreature_ExilesTwo_AndEndStepDealsFourToEachOpponent()
    {
        using var game = FourSeats();
        Creature(game, game.Alice, 4, 4);
        Creature(game, game.Alice, 3, 3);
        Creature(game, game.Bob, 4, 4);
        var damage = Damage(game);
        game.SetTurn(game.Alice);

        Enter(game, game.Alice);
        await game.ResolveAsync();

        var exiled = Exiled(game.Alice);
        exiled.Should().HaveCount(2, "Dragonhawk and the 4/4 have power 4 or greater");
        exiled.Should().OnlyContain(card => Held(card, game.Alice));
        Life(game).Should().Equal(20, 20, 20, 20);

        await EndStep(game, game.Alice);

        Life(game).Should().Equal(20, 16, 16, 16);
        damage.Should().HaveCount(3, "one damage event with one amount for each opponent");
        damage.Should().OnlyContain(hit => hit.Amount == 4);
        exiled.Should().OnlyContain(card => !Held(card, game.Alice) && card.Zone == ZoneType.Exile);

        await EndStep(game, game.Alice, turn: 5);
        Life(game).Should().Equal(20, 16, 16, 16);
    }

    [Fact]
    public async Task TheCountIsReadAsTheEntryTriggerResolves()
    {
        using var game = new TestGame(Seat(), Seat());
        var third = (Permanent)Creature(game, game.Alice, 3, 3);
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await Announce(game, game.Alice);

        third.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await game.ResolveAsync();
        Exiled(game.Alice).Should().HaveCount(2);

        third.Counters.Add(CounterType.MinusOneMinusOne, 2);
        await EndStep(game, game.Alice);
        game.Bob.LifeTotal.Should().Be(16, "the number of cards was fixed when they were exiled");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task PlayedCardsAreNotCounted(int played)
    {
        using var game = new TestGame(Seat(), Seat());
        Creature(game, game.Alice, 4, 4);
        Creature(game, game.Alice, 4, 4);
        var damage = Damage(game);
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        var exiled = Exiled(game.Alice);
        exiled.Select(card => card.Name).Should().Equal("Forest", "Grizzly Bears", "Lightning Bolt");

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(exiled[0]))).Should().BeTrue();
        if (played == 3)
        {
            await CastFromExile(game, exiled[1], "1G");
            await CastFromExile(game, exiled[2], "R", game.Alice);
        }
        var before = damage.Count;

        await EndStep(game, game.Alice);

        if (played == 3)
        {
            game.Bob.LifeTotal.Should().Be(20);
            damage.Count.Should().Be(before, "no damage is dealt at all");
        }
        else game.Bob.LifeTotal.Should().Be(16);
    }

    private static async Task CastFromExile(TestGame game, Card card, string mana, params object[] targets)
    {
        game.AddMana(game.Alice, mana);
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", card.RuntimeExileCastCost!)))).Should().BeTrue();
        await game.ResolveAsync();
    }

    [Fact]
    public async Task EnteringAndAttackingInOneTurn_MakesTwoAbilities_EachCountingItsOwnCards()
    {
        using var game = new TestGame(Seat(), Seat());
        var damage = Damage(game);
        game.SetTurn(game.Alice);
        var hawk = Enter(game, game.Alice);
        hawk.AddAbility(new KeywordAbility("Haste", hawk, game.Alice));
        await game.ResolveAsync();
        await Attack(game, game.Alice, game.Bob, hawk);
        await game.ResolveAsync();
        using (game.Game.EnterScope()) LiveAttack.End(game.Alice);

        var exiled = Exiled(game.Alice);
        exiled.Should().HaveCount(2);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(exiled[0]))).Should().BeTrue();

        await EndStep(game, game.Alice);

        damage.Where(hit => ReferenceEquals(hit.TargetPlayer, game.Bob) && hit.DamageType == DamageType.Ability)
            .Select(hit => hit.Amount).Should().Equal([2], "only the second ability's card is still exiled");
    }

    [Theory]
    [InlineData("left-exile")]
    [InlineData("returned")]
    public async Task ACardThatLeftExile_IsNotCounted_EvenIfItComesBack(string way)
    {
        using var game = new TestGame(Seat(), Seat());
        Creature(game, game.Alice, 4, 4);
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        var first = Exiled(game.Alice)[0];

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Graveyard, game.Alice);
            if (way == "returned")
                game.Services.Zones.MoveCard(first, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
        }

        await EndStep(game, game.Alice);

        game.Bob.LifeTotal.Should().Be(18, "CR 400.7: the card that came back is a new object");
    }

    [Fact]
    public async Task YourCommanderMovedToTheCommandZone_IsNotCounted()
    {
        using var game = new TestGame(new TestSeat(Commanders: ["Krenko, Mob Boss"]),
            new TestSeat(Commanders: ["Krenko, Mob Boss"]), format: GameFormat.Commander);
        var commander = game.CommandersOf(game.Alice)[0];
        game.SetTurn(game.Alice);
        // CR 903.9b asks about the library; it stays there. CR 903.9a asks once it is in exile; it goes back.
        game.Script(game.Alice).QueueYesNo(false);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Library, game.Alice);
        commander.Zone.Should().Be(ZoneType.Library);

        game.Script(game.Alice).QueueYesNo(true);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        commander.Zone.Should().Be(ZoneType.Command);
        var life = game.Bob.LifeTotal;

        await EndStep(game, game.Alice);

        game.Bob.LifeTotal.Should().Be(life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSourceLeaving_LeavesTheDamageDealtFromItsLastKnownInformation(bool beforeItResolves)
    {
        using var game = new TestGame(Seat(), Seat());
        Creature(game, game.Alice, 4, 4);
        var damage = Damage(game);
        game.SetTurn(game.Alice);
        var hawk = Enter(game, game.Alice);
        hawk.AddAbility(new KeywordAbility("Lifelink", hawk, game.Alice));
        if (beforeItResolves)
        {
            await Announce(game, game.Alice);
            game.Leave(hawk, ZoneType.Graveyard);
        }
        await game.ResolveAsync();
        var count = beforeItResolves ? 1 : 2;
        Exiled(game.Alice).Should().HaveCount(count);
        if (!beforeItResolves) game.Leave(hawk, ZoneType.Graveyard);

        await EndStep(game, game.Alice);

        game.Bob.LifeTotal.Should().Be(20 - (count * 2));
        game.Alice.LifeTotal.Should().Be(20 + (count * 2), "it had lifelink as it last existed");
        damage.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(hawk);
    }

    [Fact]
    public async Task AnOpponentTakingControlAfterwards_LeavesTheAbilityYours()
    {
        using var game = new TestGame(Seat(), Seat());
        game.SetTurn(game.Alice);
        var hawk = Enter(game, game.Alice);
        await game.ResolveAsync();
        game.Services.Effects.Register(ControlEffects.Gain(hawk, game.Bob));

        await EndStep(game, game.Bob, turn: 2);
        Life(game).Should().Equal(20, 20);

        await EndStep(game, game.Alice, turn: 3);
        Life(game).Should().Equal(20, 18);
    }

    [Fact]
    public async Task ResolvingInYourEndStep_WaitsForYourNextTurnsEndStep()
    {
        using var game = FourSeats();
        game.SetTurn(game.Alice, StepStateType.End);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        var card = Exiled(game.Alice).Single();
        Held(card, game.Alice).Should().BeTrue();

        await EndStep(game, game.Bob, turn: 2);
        await EndStep(game, game.Carol, turn: 3);
        Life(game).Should().Equal(20, 20, 20, 20);
        Held(card, game.Alice).Should().BeTrue();

        await EndStep(game, game.Alice, turn: 5);
        Life(game).Should().Equal(20, 18, 18, 18);
    }

    [Fact]
    public async Task AsYourEndStepBegins_TheCardsCannotBePlayedInResponse()
    {
        using var game = new TestGame(Seat(), Seat());
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        var card = Exiled(game.Alice).Single();
        bool? heldWhileResolving = null;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (_, _) => true,
            (intent, _) =>
            {
                heldWhileResolving = Held(card, game.Alice);
                return intent;
            }));

        await EndStep(game, game.Alice);

        heldWhileResolving.Should().BeFalse();
        game.Bob.LifeTotal.Should().Be(18);
    }

    [Fact]
    public async Task ATokenCopyCountsAndDealsForItsOwnController()
    {
        using var game = new TestGame(Seat(), Seat());
        var original = (Permanent)game.Place(game.Alice, Name);
        game.SetTurn(game.Bob);
        using (game.Game.EnterScope())
            TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones);
        await game.ResolveAsync();
        Exiled(game.Alice).Should().BeEmpty();
        Exiled(game.Bob).Should().HaveCount(1);

        await EndStep(game, game.Bob);

        Life(game).Should().Equal(18, 20);
    }

    [Theory]
    [InlineData("opponent")]
    [InlineData("controller")]
    public async Task APlayerConceding_LeavesTheOthersDamagedOrTheAbilityGone(string who)
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();

        using (game.Game.EnterScope())
            game.Game.Leave(who == "opponent" ? game.Bob : game.Alice, LeaveReason.Conceded);
        await EndStep(game, who == "opponent" ? game.Alice : game.Carol);

        game.Carol.LifeTotal.Should().Be(who == "opponent" ? 18 : 20);
        if (who == "controller") game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    [Theory]
    [InlineData("opponent")]
    [InlineData("controller")]
    public async Task APlayerConcedingWithTheTriggerOnTheStack_LeavesTheOthersDamagedOrTheAbilityGone(string who)
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        await PutTheDelayedTriggerOnTheStack(game);

        using (game.Game.EnterScope())
            game.Game.Leave(who == "opponent" ? game.Bob : game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        game.Carol.LifeTotal.Should().Be(who == "opponent" ? 18 : 20, "CR 800.4a");
    }

    [Fact]
    public async Task TheOwnerOfAStolenSourceLeaving_LeavesTheAbilityOfItsController()
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        var hawk = (Permanent)game.Place(game.Bob, Name);
        game.Services.Effects.Register(ControlEffects.Gain(hawk, game.Alice));
        game.SetTurn(game.Alice);
        await Attack(game, game.Alice, game.Carol, hawk);
        await game.ResolveAsync();
        using (game.Game.EnterScope()) LiveAttack.End(game.Alice);
        Exiled(game.Alice).Should().HaveCount(1);

        using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await EndStep(game, game.Alice);

        game.Carol.LifeTotal.Should().Be(18, "CR 800.4a takes Dragonhawk, not the ability Alice controls");
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task NoCreatureOfThatPower_ExilesNothing_AndDealsNothing()
    {
        using var game = new TestGame(Seat(), Seat());
        var damage = Damage(game);
        game.SetTurn(game.Alice);
        var hawk = Enter(game, game.Alice);
        await Announce(game, game.Alice);
        game.Leave(hawk, ZoneType.Graveyard);
        await game.ResolveAsync();
        Exiled(game.Alice).Should().BeEmpty();

        await EndStep(game, game.Alice);

        damage.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardLeavingExileWithTheTriggerOnTheStack_IsNotCounted(bool returns)
    {
        using var game = new TestGame(Seat(), Seat());
        Creature(game, game.Alice, 4, 4);
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();
        await PutTheDelayedTriggerOnTheStack(game);
        var first = Exiled(game.Alice)[0];

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Hand, game.Alice);
            if (returns) game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Exile, game.Alice);
        }
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18, "the cards are counted as the ability resolves (CR 608.2h, 400.7)");
    }

    [Fact]
    public async Task ADamageDoublerSeesOneHitPerOpponent_AndPreventionAppliesToTheTotal()
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        Creature(game, game.Alice, 4, 4);
        game.Place(game.Alice, "Furnace of Rath");
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, game.Carol),
            (intent, _) => intent with { Amount = Math.Max(0, intent.Amount - 3) }));
        var damage = Damage(game);
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        await game.ResolveAsync();

        await EndStep(game, game.Alice);

        damage.Where(hit => ReferenceEquals(hit.TargetPlayer, game.Bob)).Select(hit => hit.Amount).Should()
            .Equal([8], "two cards are one hit of four, doubled");
        game.Bob.LifeTotal.Should().Be(12);
        // Three is prevented from the one hit of four, before or after it is doubled; two hits of two would lose it all.
        var carols = damage.Where(hit => ReferenceEquals(hit.TargetPlayer, game.Carol)).Should().ContainSingle().Which;
        carols.Amount.Should().BeOneOf(2, 5);
    }

    [Theory]
    [InlineData("waiting")]
    [InlineData("exiled")]
    [InlineData("stacked")]
    public async Task AForkKeepsItsOwnCardsAndCount(string at)
    {
        using var game = new TestGame(Seat(), Seat());
        Creature(game, game.Alice, 4, 4);
        game.SetTurn(game.Alice);
        Enter(game, game.Alice);
        if (at != "waiting") await game.ResolveAsync();
        if (at == "stacked")
        {
            await PutTheDelayedTriggerOnTheStack(game);
        }

        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        foreach (var sandbox in new[] { child, parent })
        {
            Assert.True(sandbox.State.IsComplete);
            var alice = sandbox.Game.Players[0];
            var bob = sandbox.Game.Players[1];
            using (sandbox.UncheckedDriver.Open())
            {
                await sandbox.UncheckedDriver.PriorityRoundAsync();
                Exiled(alice).Should().HaveCount(2);
                if (at != "stacked")
                {
                    // The first card leaves exile in this copy only.
                    sandbox.Game.Services.Zones.MoveCard(Exiled(alice)[0], ZoneType.Exile, ZoneType.Graveyard, alice);
                    sandbox.UncheckedDriver.BeginStep(StepStateType.End);
                    await sandbox.UncheckedDriver.PriorityRoundAsync();
                }
            }
            bob.LifeTotal.Should().Be(at == "stacked" ? 16 : 18);
            game.Bob.LifeTotal.Should().Be(20);
        }

        SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(7),
            _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task TheGameReplaysFromItsSave()
    {
        const int seed = 7200;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Name], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"],
                Library: ["Forest", "Forest", "Forest"]),
            new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var spell = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Name);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.Seats[1].LifeTotal == 20)
            {
                await live.SubmitAsync(Next(prompt) with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            live.Seats.Select(p => p.LifeTotal).Should().Equal(20, 18, 18);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position, _ => { }, stop.Token).WaitAsync(HangGuard.Bound);

            replay.Seats.Select(p => p.LifeTotal).Should().Equal(20, 18, 18);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        GameCommand Next(PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions is { } legal
                && legal.CastableCardIds.Contains(spell.InstanceId))
                return LiveTable.Cast(spell);
            return SnapshotReplayTests.NextCommand(live, prompt);
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}
