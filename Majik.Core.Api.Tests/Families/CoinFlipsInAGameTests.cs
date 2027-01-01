using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Rules;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Checks the flip after control changes, and the combat flip when the damaged creature has already died.")]
public sealed class CoinFlipsInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ManaCrypt_OppositeCallsOnTheSameFlipOnlyDamageTheLoser(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        await PlayCrypt();
    }

    [Fact]
    public async Task ManaCrypt_ThePrintedReadingRejectsFourDamage()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Mana Crypt")!;
        var upkeep = Assert.Single(PrintedLines.Of(card), line => line.Text.StartsWith("At the beginning", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, upkeep));
        var runner = ProofRunner.For(new TriggeredLineProof());
        var fourDamage = reading with { Parameters = reading.Parameters.Replace("3 damage", "4 damage", StringComparison.Ordinal) };
        await runner.Baseline(reading);
        Assert.True(await runner.Kills(reading, fourDamage));
    }

    internal static async Task PlayCrypt()
    {
        var heads = await CastAndCall(CoinFace.Heads);
        var tails = await CastAndCall(CoinFace.Tails);
        var protectedSeat = await CastAndCall(heads.Won ? CoinFace.Tails : CoinFace.Heads, prevent: true);

        Assert.Equal(heads.Face, tails.Face);
        Assert.NotEqual(heads.Won, tails.Won);
        Assert.Equal(heads.Won ? 0 : 3, heads.Damage);
        Assert.Equal(tails.Won ? 0 : 3, tails.Damage);
        Assert.False(protectedSeat.Won);
        Assert.Equal(0, protectedSeat.Damage);
    }

    [Fact]
    public async Task ManaCrypt_TheNewControllerCallsOnTheirUpkeep()
    {
        using var game = new TestGame(carol: new());
        var crypt = (Permanent)game.Place(game.Carol, "Mana Crypt");
        crypt.ChangeController(game.Alice);
        crypt.ChangeController(game.Bob);
        var flipped = game.Record<CoinFlippedEvent>();

        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Empty(flipped);
        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        Assert.True(game.Alice.HasLost);
        Assert.True(crypt.IsPresentOnBattlefield);

        game.Script(game.Bob).QueueMode((int)CoinFace.Tails);
        game.SetTurn(game.Bob);
        await game.BeginStepAsync(StepStateType.Upkeep);
        var result = Assert.Single(flipped);
        Assert.Same(game.Bob, result.Flipper);
        Assert.Equal(CoinFace.Tails, result.Call);
    }

    [Fact]
    public async Task ManaCrypt_IsAdmittedInAStrictVintageGame()
    {
        using var game = new TestGame(format: GameFormat.Vintage, playersGame: true);
        var crypt = game.Place(game.Alice, "Mana Crypt", ZoneType.Hand);
        Assert.True(CardImplementation.IsPlayable(crypt, out var reason), reason);
        Assert.True(await game.CastAsync(game.Alice, crypt));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, crypt.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PlanarChaos_OnlyTheCasterCallsAndTheLostFlipCountersTheirSpell(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        var heads = await CounterOnLose(CoinFace.Heads);
        var tails = await CounterOnLose(CoinFace.Tails);

        Assert.NotEqual(heads, tails);
    }

    internal static async Task<bool> CounterOnLose(CoinFace call, string name = "Planar Chaos")
    {
        using var game = new TestGame(seed: 705);
        var source = game.Place(game.Alice, name);
        return await CounterOnLose(game, source, call, sourceLeaves: false);
    }

    internal static async Task<bool> CounterOnLose(TestGame game, ICard source, CoinFace call, bool sourceLeaves)
    {
        var controller = Assert.IsAssignableFrom<Permanent>(source).Controller!;
        var caster = game.Players.Last(seat => seat != controller);
        var life = controller.LifeTotal;
        game.SetTurn(caster);
        var bolt = game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        var resolved = game.Record<DamageDealtEvent>();
        var flips = game.Record<CoinFlippedEvent>();
        game.AddMana(caster, "R");
        game.Script(caster).QueueMode((int)call);
        game.Script(controller).QueueMode((int)call); // never asked: the spell is not theirs
        Assert.True(await game.CastAsync(caster, bolt, controller));
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        var flip = Assert.Single(flips);
        Assert.Same(caster, flip.Flipper);
        Assert.Equal(call, flip.Call);
        var lost = flip.Face != call;
        Assert.Equal(!lost, flip.Won);
        Assert.Equal(lost ? 0 : 3, resolved.Sum(hit => hit.Amount));
        Assert.Equal(life - (lost ? 0 : 3), controller.LifeTotal);
        return lost;
    }

    [Fact]
    public async Task AnIllegalSoleTargetSkipsTheCallAndBothArms()
    {
        using var game = new TestGame();
        var random = new GameRandom(705);
        using (game.Game.EnterScope()) GameRandomRegistry.Set(game.Alice, random);
        var source = (Permanent)game.Place(game.Alice, "Goblin Archaeologist");
        await CoinActivationGame.Play(game, game.Alice, source,
            "{R}, {T}: Flip a coin. If you win the flip, destroy target artifact and untap this creature. If you lose the flip, sacrifice this creature.",
            CoinFace.Tails, missing: "target");
        Assert.False(random.HasDrawn);
    }

    [Fact]
    public async Task StrongboxDrawsForTheActivatorEvenAfterAnotherPlayerTakesIt()
    {
        using var game = new TestGame(carol: new(), seed: 705);
        var box = (Permanent)game.Place(game.Alice, "Sorcerer's Strongbox");
        var call = new GameRandom(705).FlipCoin() ? CoinFace.Heads : CoinFace.Tails;
        Assert.True(await CoinActivationGame.Play(game, game.Alice, box,
            "{2}, {T}: Flip a coin. If you win the flip, sacrifice this artifact and draw three cards.",
            call, change: "control"));
        Assert.Same(game.Bob, box.Controller);
        Assert.Equal(ZoneType.Battlefield, box.Zone);
    }

    [Fact]
    public async Task BothStackedFreneticAbilitiesFlipAfterTheCreatureLeaves()
    {
        using var game = new TestGame(carol: new(), seed: 705);
        var efreet = (Permanent)game.Place(game.Alice, "Frenetic Efreet");
        var ability = Assert.Single(efreet.Abilities.OfType<ActivatedAbility>());
        var flips = game.Record<CoinFlippedEvent>();
        game.Script(game.Alice).QueueMode((int)CoinFace.Heads);
        game.Script(game.Alice).QueueMode((int)CoinFace.Tails);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.Leave(efreet, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(new CoinFace?[] { CoinFace.Heads, CoinFace.Tails }, flips.Select(flip => flip.Call));
        Assert.All(flips, flip => Assert.Same(game.Alice, flip.Flipper));
        Assert.NotEqual(flips[0].Batch, flips[1].Batch);
        Assert.True(flips[0].FirstThisTurn);
        Assert.False(flips[1].FirstThisTurn);
        Assert.Equal(ZoneType.Exile, efreet.Zone);
    }

    [Theory]
    [InlineData("Scoria Wurm", ZoneType.Hand)]
    [InlineData("Planar Chaos", ZoneType.Graveyard)]
    public async Task AFailedUpkeepFlipMovesThePermanentToItsOwnersZone(string name, ZoneType destination)
    {
        foreach (var call in new[] { CoinFace.Heads, CoinFace.Tails })
        {
            using var game = new TestGame(carol: new(), seed: 705);
            var source = (Permanent)game.Place(game.Alice, name);
            source.ChangeController(game.Carol);
            game.SetTurn(game.Carol);
            game.Script(game.Carol).QueueMode((int)call);
            var flips = game.Record<CoinFlippedEvent>();

            await game.BeginStepAsync(StepStateType.Upkeep);

            var flip = Assert.Single(flips);
            Assert.Same(game.Carol, flip.Flipper);
            Assert.Equal(call, flip.Call);
            var lost = flip.Face != call;
            Assert.Equal(lost ? destination : ZoneType.Battlefield, source.Zone);
            if (lost)
                Assert.Contains(source, destination == ZoneType.Hand
                    ? game.Alice.Zones.Hand.CardsView : game.Alice.Zones.Graveyard.CardsView);
        }
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task WildWurmOnlyReturnsAfterALostEntryFlip(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        foreach (var call in new[] { CoinFace.Heads, CoinFace.Tails })
        {
            using var game = new TestGame(seed: 705);
            var wurm = game.Place(game.Alice, "Wild Wurm", ZoneType.Hand);
            game.AddMana(game.Alice, "CCCR");
            game.Script(game.Alice).QueueMode((int)call);
            var flips = game.Record<CoinFlippedEvent>();
            var moves = game.Record<CardMovedEvent>();

            Assert.True(await game.CastAsync(game.Alice, wurm));
            await game.ResolveAsync();

            var flip = Assert.Single(flips);
            Assert.Contains(moves, move => move.Card == wurm && move.ToZone == ZoneType.Battlefield);
            Assert.Equal(flip.Face == call ? ZoneType.Battlefield : ZoneType.Hand, wurm.Zone);
        }
    }

    [Fact]
    public async Task AStackCopyCallsForItsOwnControllerAfterTheSourceLeaves()
    {
        using var game = new TestGame(carol: new(), seed: 705);
        var source = (Permanent)game.Place(game.Alice, "Tavern Swindler");
        source.ClearSummoningSickness();
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var flips = game.Record<CoinFlippedEvent>();
        var originalLife = game.Alice.LifeTotal;
        var copyLife = game.Carol.LifeTotal;
        game.Script(game.Alice).QueueMode((int)CoinFace.Tails);
        game.Script(game.Carol).QueueMode((int)CoinFace.Heads);

        Assert.True(await game.ActivateAsync(game.Alice, activation));
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        OntoTheStack.CopyActivation(game.Services.Stack, original, game.Carol, game.Services.EventBus);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Collection(flips,
            copy => Check(copy, game.Carol, CoinFace.Heads, copyLife),
            first => Check(first, game.Alice, CoinFace.Tails, originalLife - 3));
        Assert.NotEqual(flips[0].Batch, flips[1].Batch);
        Assert.Equal(ZoneType.Exile, source.Zone);

        static void Check(CoinFlippedEvent flip, Majik.Core.Players.Player seat, CoinFace call, int paidLife)
        {
            Assert.Same(seat, flip.Flipper);
            Assert.Equal(call, flip.Call);
            Assert.Equal(paidLife + (flip.Face == call ? 6 : 0), seat.LifeTotal);
        }
    }

    [Fact]
    public async Task TavernSwindlerCanPayThreeLifeAndLosesBeforeItCanFlip()
    {
        using var game = new TestGame(new(Life: 3), carol: new());
        var swindler = (Permanent)game.Place(game.Alice, "Tavern Swindler");
        swindler.ClearSummoningSickness();
        var ability = Assert.Single(swindler.Abilities.OfType<ActivatedAbility>());
        var flips = game.Record<CoinFlippedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.True(game.Alice.HasLost);
        Assert.Empty(flips);
    }

    [Theory]
    [InlineData("Grizzly Bears", CoinFace.Heads)]
    [InlineData("Grizzly Bears", CoinFace.Tails)]
    [InlineData("Llanowar Elves", CoinFace.Heads)]
    public Task CreepyDoll_FlipsEvenWhenCombatDamageKilledItsVictim(string name, CoinFace call) =>
        PlayDoll(name, call);

    internal static async Task PlayDoll(string blockerName, CoinFace call, string name = "Creepy Doll",
        Variant variant = Variant.Plain)
    {
        using var game = Table.New(variant, deck: ["Forest"]);
        var doll = Table.Of(game).Put(name);
        await AttackIntoBlockerAndFlip(game, doll, blockerName, call, sourceLeaves: false);
    }

    internal static async Task AttackIntoBlockerAndFlip(
        TestGame game, Permanent source, string blockerName, CoinFace call, bool sourceLeaves)
    {
        source.ClearSummoningSickness();
        var controller = source.Controller!;
        var defender = game.Players.Last(seat => seat != controller);
        var blocker = (Permanent)game.Place(defender, blockerName);
        var bystander = game.Place(defender, "Grizzly Bears");
        game.Script(controller).QueueAttackers(new CombatPlan([new(source, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, source)]));
        if (sourceLeaves)
            game.Script(controller).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                game.Leave(source, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        game.Script(controller).QueueMode((int)call);
        var flips = game.Record<CoinFlippedEvent>();
        await game.RunTurnAsync(controller);

        var flip = Assert.Single(flips);
        Assert.Same(controller, flip.Flipper);
        Assert.Equal(call, flip.Call);
        Assert.Equal(sourceLeaves ? ZoneType.Exile : ZoneType.Battlefield, source.Zone);
        Assert.Equal(flip.Won == true || blockerName == "Llanowar Elves" ? ZoneType.Graveyard : ZoneType.Battlefield,
            blocker.Zone);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AnAttackingSkyclawThrashGrowsAndFliesOnlyOnAWin(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        Assert.NotEqual(await Play(CoinFace.Heads), await Play(CoinFace.Tails));

        static async Task<bool> Play(CoinFace call)
        {
            using var game = new TestGame(new(Deck: ["Island"]), seed: 705);
            var thrash = (Permanent)game.Place(game.Alice, "Skyclaw Thrash");
            thrash.ClearSummoningSickness();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(thrash, game.Bob)]));
            game.Script(game.Alice).QueueMode((int)call);
            var flips = game.Record<CoinFlippedEvent>();
            (int Power, int Toughness, bool Flying)? afterFlip = null;
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                afterFlip = Stats();
                return PriorityAction.Pass;
            });

            await game.RunTurnAsync(game.Alice);
            var flip = Assert.Single(flips);
            Assert.Same(game.Alice, flip.Flipper);
            var won = Assert.IsType<bool>(flip.Won);
            Assert.Equal(won ? (5, 5, true) : (4, 4, false), afterFlip);
            Assert.Equal((4, 4, false), Stats());
            return won;

            (int Power, int Toughness, bool Flying) Stats() =>
                (thrash.GetEffectivePower(), thrash.GetEffectiveToughness(), CombatAbilities.HasFlying(thrash));
        }
    }

    [Fact]
    public async Task ReplayedCallsGiveTheSameResultAndPosition()
    {
        var commands = new List<BotDecisionRecord>();
        var recorded = await Play(script => new RecordingPlayerAgent(script, record =>
        {
            commands.Add(record);
            return Task.CompletedTask;
        }));
        var reader = new ScriptedPlayerAgent(commands);
        var replayed = await Play(_ => reader);
        Assert.Equal(recorded, replayed);
        Assert.True(reader.Exhausted);

        static async Task<(CoinFace? Call, CoinFace Face, bool? Won, string State)> Play(
            Func<ScriptedAgent, IPlayerAgent> agent)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(705));
            using var game = new TestGame(seed: 705);
            game.Place(game.Alice, "Mana Crypt");
            game.Script(game.Alice).QueueMode((int)CoinFace.Tails);
            game.SetAgent(game.Alice, agent(game.Script(game.Alice)));
            var flips = game.Record<CoinFlippedEvent>();
            await game.BeginStepAsync(StepStateType.Upkeep);
            var kept = Assert.Single(flips);
            return (kept.Call, kept.Face, kept.Won,
                StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        }
    }

    [Theory, InlineData(0), InlineData(1), InlineData(100)]
    public async Task ALogicalSlotYieldsExactlyOnePublicResult(int count)
    {
        using var game = new TestGame(seed: 705);
        var flips = game.Record<CoinFlippedEvent>();
        var resolution = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null);
        var slots = Enumerable.Range(0, count).Select(i => new CoinFlipIntent(game.Alice, i, Called: false, game.Bob)).ToArray();
        var results = await CoinFlipAction.ResolveAsync(resolution, slots, "Coin fixture");

        Assert.Equal(count, results.Length);
        Assert.Equal(Enumerable.Range(0, count), flips.Select(flip => flip.Index));
        Assert.All(results, result => Assert.Same(game.Bob, result.Intent.AssociatedPlayer));
        Assert.All(flips, flip =>
        {
            Assert.Same(game.Alice, flip.Flipper);
            Assert.Equal(flips[0].Batch, flip.Batch);
            Assert.Equal(flip.Index == 0, flip.FirstInBatch);
            Assert.True(flip.FirstThisTurn);
            Assert.Null(flip.Call);
            Assert.Null(flip.Won);
            var payload = EventPayloadBuilder.Build(flip, game.Bob);
            Assert.Equal(flip.Face.ToString(), payload.GetProperty("face").GetString());
            Assert.Equal(JsonValueKind.Null, payload.GetProperty("call").ValueKind);
            Assert.Equal(JsonValueKind.Null, payload.GetProperty("won").ValueKind);
        });
    }

    [Theory, InlineData(0), InlineData(1), InlineData(100)]
    public void AFaceOnlyBatchLeavesThePositionUnchanged(int count)
    {
        using var game = new TestGame(seed: 705);
        using var scope = game.Game.EnterScope();
        var resolution = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null);
        var slots = Enumerable.Range(0, count).Select(i => new CoinFlipIntent(game.Alice, i, Called: false)).ToArray();
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var measuredCount = 0;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            measuredCount = CoinFlipAction.ResolveAsync(resolution, slots, "Coin fixture").GetAwaiter().GetResult().Length;
        });
        if (count == 0) bytes.AtMost(0);
        Assert.Equal(count, measuredCount);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        output.WriteLine($"{count} logical flips: {bytes.ObservedBytes:N0} allocated bytes in a game with no outcome instructions.");
    }

    private static async Task<(CoinFace Face, bool Won, int Damage)> CastAndCall(CoinFace call, bool prevent = false)
    {
        using var game = new TestGame(seed: 705);
        var crypt = (Permanent)game.Place(game.Alice, "Mana Crypt", ZoneType.Hand);
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, crypt), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, crypt.Zone);
        Assert.True(CurrentCharacteristics.HasType(crypt, CardType.Artifact));

        var mana = Assert.Single(EffectiveManaAbilities.For(crypt, game.Services.Effects));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(crypt, mana)));
        Assert.True(crypt.IsTapped);
        Assert.Equal(2, game.Alice.ManaPool.Colorless);

        if (prevent) game.Services.Replacements.Register(new FiniteDamageShield(game.Alice, 3));
        game.Script(game.Alice).QueueMode((int)call);
        var flipped = game.Record<CoinFlippedEvent>();
        var damage = game.Record<DamageDealtEvent>();
        var order = new List<string>();
        game.Services.EventBus.Subscribe<CoinFlippedEvent>(_ => order.Add("flip"));
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => order.Add("damage"));
        game.Services.EventBus.Subscribe<PriorityReceivedEvent>(_ => order.Add("priority"));
        await game.BeginStepAsync(StepStateType.Upkeep);

        var result = Assert.Single(flipped);
        Assert.Same(game.Alice, result.Flipper);
        Assert.Equal(call, result.Call);
        Assert.Equal(call == result.Face, result.Won);
        Assert.True(result.FirstInBatch);
        Assert.True(result.FirstThisTurn);
        var total = damage.Sum(hit => hit.Amount);
        Assert.Equal(20 - total, game.Alice.LifeTotal);
        if (total > 0) Assert.Equal(order.IndexOf("flip") + 1, order.IndexOf("damage"));

        return (result.Face, result.Won!.Value, total);
    }
}
