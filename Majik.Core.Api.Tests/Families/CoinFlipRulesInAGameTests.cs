using System.Reflection;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a coin flip does beyond its two printed branches: who is left to call, what a copy of the game keeps, how a
/// replaced flip is kept, and what the bots stake on one (CR 500.7, 608.2b, 614.1a, 705.1–3, 800.4a).</summary>
[WholeCards.OwnCardRows("Shows when each bot stakes a card on a coin, and when it keeps the card instead.")]
public sealed class CoinFlipRulesInAGameTests
{
    private const int Seed = 705;

    private static CoinFace FirstFace => new GameRandom(Seed).FlipCoin() ? CoinFace.Heads : CoinFace.Tails;
    private static CoinFace Other(CoinFace face) => face == CoinFace.Heads ? CoinFace.Tails : CoinFace.Heads;
    private static IPlayerAgent Bot(Player seat, bool client) =>
        client ? BotSeat.Create(seat, "Midrange", seed: 1) : new HeuristicBotAgent();

    // ── Who is left (CR 800.4a) ─────────────────────────────────────────────

    [Theory, InlineData(2), InlineData(4)]
    public async Task ACasterWhoConcedesAtTheCallFlipsNothingAndTheOthersPlayOn(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: Seed);
        game.Place(game.Alice, "Planar Chaos");
        var caster = game.Players[^1];
        var bolt = game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        var flips = game.Record<CoinFlippedEvent>();
        game.SetTurn(caster);
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, bolt, game.Alice));
        game.Script(caster).QueueMode((int)FirstFace); // an answer that comes too late
        game.SetAgent(caster, AtTheCall.For(game.Script(caster), () => game.Game.Leave(caster, LeaveReason.Conceded)));

        await game.ResolveAsync();

        Assert.True(caster.HasLost);
        Assert.Empty(flips);
        if (seats > 2) Assert.True(game.Services.Stack.IsEmpty);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(seats - 1, game.Players.Count(seat => !seat.HasLost));
    }

    [Fact]
    public async Task PlanarChaosStillAsksTheCasterOfASpellThatIsAlreadyGone()
    {
        using var game = new TestGame(seed: Seed);
        game.Place(game.Alice, "Planar Chaos");
        var flips = game.Record<CoinFlippedEvent>();
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "R");
        game.Script(game.Bob).QueueMode((int)Other(FirstFace));
        Assert.True(await game.CastAsync(game.Bob, bolt, game.Alice));
        using (game.Game.EnterScope())
            game.Services.Stack.Remove(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single());

        await game.ResolveAsync();

        Assert.Same(game.Bob, Assert.Single(flips).Flipper);
        Assert.False(flips[0].Won);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task CreepyDollSparesAVictimThatLeftAndCameBack()
    {
        using var game = new TestGame(new(Deck: ["Forest"]), seed: Seed);
        var doll = (Permanent)game.Place(game.Alice, "Creepy Doll");
        doll.ClearSummoningSickness();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(doll, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(bears, doll)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Leave(bears, ZoneType.Exile);
            game.Place(game.Bob, bears);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueMode((int)FirstFace);
        var flips = game.Record<CoinFlippedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.True(Assert.Single(flips).Won);
        Assert.Equal(ZoneType.Battlefield, bears.Zone); // CR 400.7
    }

    // ── Extra turns (CR 500.7) ──────────────────────────────────────────────

    [Theory, InlineData(2), InlineData(4)]
    public async Task StitchInTimeGivesItsCasterTheVeryNextTurnAndThenTheTableGoesOn(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        foreach (var won in new[] { true, false })
        {
            var seat = new TestSeat(Deck: ScenarioKit.Library);
            using var game = seats == 2 ? new TestGame(seat, seat, seed: Seed)
                : new TestGame(seat, seat, seat, Seed, dave: seat);
            game.SetTurn(game.Alice);
            game.Script(game.Alice).QueueMode((int)(won ? FirstFace : Other(FirstFace)));
            await ScenarioKit.Cast(game, game.Alice, "Stitch in Time", "CUR");
            await game.ResolveAsync();
            var starts = game.Record<TurnStartedEvent>();

            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 3);

            Assert.Equal(won ? [game.Alice, game.Bob] : new[] { game.Bob, game.Players[2 % seats] },
                starts.Select(start => start.Player));
        }
    }

    [Fact]
    public void ACopyOfTheGameKeepsTheOrderOfTheWaitingTurnsAndWhoHasFlipped()
    {
        using var game = new TestGame(seed: Seed);
        foreach (var player in new[] { game.Alice, game.Bob, game.Bob }) game.Services.ExtraTurns.EnqueueExtraTurn(player);
        game.Services.TurnState.RecordCoinFlip(game.Bob.Id);

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack,
            game.Services.TurnState, game.Services.Cards).Game;

        Assert.Equal(new[] { copy.PlayersAsSetUp[1], copy.PlayersAsSetUp[1], copy.PlayersAsSetUp[0] }, Drain(copy));
        Assert.True(copy.Services.TurnState.HasFlipped(copy.PlayersAsSetUp[1].Id));
        Assert.False(copy.Services.TurnState.HasFlipped(copy.PlayersAsSetUp[0].Id));
        Assert.Equal(new[] { game.Bob, game.Bob, game.Alice }, Drain(game.Game)); // the copy took none of them
        game.Services.TurnState.Reset();
        Assert.False(game.Services.TurnState.HasFlipped(game.Bob.Id));

        static List<Player> Drain(Majik.Core.Game.Game from)
        {
            var turns = new List<Player>();
            while (from.Services.ExtraTurns.TryDequeueNext(out var next)) turns.Add(next!);
            return turns;
        }
    }

    // ── A replaced flip (CR 614.1a, 614.5, 705.3) ───────────────────────────

    [Theory, InlineData(1), InlineData(2)]
    public async Task EachDoublingFlipsAPairOfWhichOneIsKept(int doublings)
    {
        using var game = new TestGame(seed: Seed);
        for (var i = 0; i < doublings; i++)
            game.Services.Replacements.Register(new Replaces(game.Alice, flip => flip.DoublePhysicalCoins()));
        var random = new GameRandom(Seed);
        var faces = Enumerable.Range(0, 1 << doublings)
            .Select(_ => random.FlipCoin() ? CoinFace.Heads : CoinFace.Tails).ToArray();
        game.Script(game.Alice).QueueMode((int)CoinFace.Tails); // the call; then the last coin of each pair
        for (var i = 1; i < faces.Length; i++) game.Script(game.Alice).QueueMode(1);

        var (results, flips) = await Flip(game, called: true);

        var kept = Assert.Single(results);
        Assert.Equal(faces[^1], kept.Face);
        Assert.Equal(faces[^1] == CoinFace.Tails, kept.Won);
        Assert.Equal(faces[^1], Assert.Single(flips).Face); // the other coins are no events
    }

    [Fact]
    public async Task ADoubledFlipOfAnotherPlayerIsNotDoubled()
    {
        using var game = new TestGame(seed: Seed);
        game.Services.Replacements.Register(new Replaces(game.Bob, flip => flip.DoublePhysicalCoins()));
        Assert.Equal(FirstFace, Assert.Single((await Flip(game, called: false)).Results).Face);
    }

    [Theory, InlineData(CoinFace.Heads), InlineData(CoinFace.Tails)]
    public async Task AForcedFaceAndAForcedWinHoldEvenWithoutACall(CoinFace face)
    {
        using var game = new TestGame(seed: Seed);
        game.Services.Replacements.Register(new Replaces(game.Alice, flip => flip with { ForcedFace = face, ForcedWin = true }));
        var (results, flips) = await Flip(game, called: false);
        var kept = Assert.Single(results);
        Assert.Equal((face, true, (CoinFace?)null), (kept.Face, kept.Won, kept.Call));
        Assert.True(Assert.Single(flips).Won);
    }

    private static async Task<(IReadOnlyList<CoinFlipResult> Results, List<CoinFlippedEvent> Flips)> Flip(TestGame game, bool called)
    {
        var flips = game.Record<CoinFlippedEvent>();
        using var scope = game.Game.EnterScope();
        var resolution = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null);
        var results = await CoinFlipAction.ResolveAsync(resolution, [new(game.Alice, 0, called)], "Coin fixture");
        return (results, flips);
    }

    // ── "If it comes up heads" (CR 705.2) ───────────────────────────────────

    [Fact]
    public async Task AFaceOnlyFlipAsksNobodyAndDoesTheBranchOfItsFace()
    {
        var family = new InstructionSpellFamily();
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(new LineReading(InstructionSpellFamily.FamilyName,
            "flip-coins;flip a coin. If it comes up heads, you gain 2 life. If it comes up tails, you gain 5 life")));
        foreach (var seed in new[] { 1, 2, 3, 4, 5, 6 })
        {
            using var game = new TestGame(seed: seed);
            var card = game.Place(game.Alice, DefinitionBuild.Build(
                CardDefinition.Instant("Coin Fixture", "{R}").WithSpell(spell).Build(), game.Alice), ZoneType.Hand);
            game.SetAgent(game.Alice, AtTheCall.For(game.Script(game.Alice), () => Assert.Fail("Nobody calls this flip.")));
            game.AddMana(game.Alice, "R");
            var flips = game.Record<CoinFlippedEvent>();
            Assert.True(await game.CastAsync(game.Alice, card));
            await game.ResolveAsync();

            var flip = Assert.Single(flips);
            Assert.Null(flip.Won);
            Assert.Equal(20 + (flip.Face == CoinFace.Heads ? 2 : 5), game.Alice.LifeTotal);
        }
    }

    // ── The bots ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Frenetic Efreet", false, 2), InlineData("Frenetic Efreet", true, 2)]
    [InlineData("Frenetic Efreet", false, 4), InlineData("Frenetic Efreet", true, 4)]
    [InlineData("Viashino Sandswimmer", false, 2), InlineData("Viashino Sandswimmer", true, 2)]
    [InlineData("Viashino Sandswimmer", false, 4), InlineData("Viashino Sandswimmer", true, 4)]
    public async Task ABotStakesItsCreatureOnlyWhenItIsDyingAnyway(string name, bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: Seed);
        var creature = (Permanent)game.Place(game.Alice, name);
        creature.ClearSummoningSickness();
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        var flips = game.Record<CoinFlippedEvent>();

        await game.ResolveAsync();
        Assert.Empty(flips);

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", creature);
        await game.ResolveAsync();

        Assert.InRange(flips.Count, 1, 2);
        Assert.All(flips, flip => Assert.Same(game.Alice, flip.Flipper));
        Assert.Equal(flips[0].Won == true ? name == "Frenetic Efreet" ? ZoneType.Battlefield : ZoneType.Hand : ZoneType.Graveyard,
            creature.Zone);
    }

    [Theory]
    [InlineData(false, 4, 1), InlineData(true, 4, 1)]
    [InlineData(false, 3, 0), InlineData(true, 3, 0)]
    public async Task ABotPaysForTheStrongboxWithItsLandsWhileACardIsLeftForItsNextDraw(bool client, int library, int uses)
    {
        using var game = new TestGame(new(Deck: Enumerable.Repeat("Forest", library).ToArray()), seed: Seed);
        game.Place(game.Alice, "Sorcerer's Strongbox");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Mountain");
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        var flips = game.Record<CoinFlippedEvent>();
        await game.ResolveAsync();
        Assert.Equal(uses, flips.Count);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task ABotDoesNotPlayAManaCryptThatCanKillItInItsNextUpkeep(bool client)
    {
        Assert.Equal(ZoneType.Hand, await Played(3));
        Assert.Equal(ZoneType.Battlefield, await Played(4));

        async Task<ZoneType> Played(int life)
        {
            using var game = new TestGame(new(Life: life), seed: Seed);
            var crypt = game.Place(game.Alice, "Mana Crypt", ZoneType.Hand);
            game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
            for (var i = 0; i < 2; i++) game.Place(game.Alice, "Mountain");
            game.SetAgent(game.Alice, Bot(game.Alice, client));
            await game.ResolveAsync();
            return crypt.Zone;
        }
    }

    [Theory]
    [InlineData("Puppet's Verdict", "", "", false)]
    [InlineData("Puppet's Verdict", "Hill Giant", "", false)]
    [InlineData("Puppet's Verdict", "", "Colossal Dreadmaw", true)]
    [InlineData("Winter Sky", "", "", false)]
    [InlineData("Winter Sky", "Llanowar Elves", "", false)]
    [InlineData("Winter Sky", "", "Llanowar Elves", true)]
    public async Task ABotCastsAFlipOnlyWhenTheTwoBranchesTogetherGainSomething(string name, string mine, string theirs, bool casts)
    {
        foreach (var client in new[] { false, true })
        {
            var seat = new TestSeat(Deck: ScenarioKit.Library);
            using var game = new TestGame(seat, seat, seed: Seed);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            if (mine.Length > 0) game.Place(game.Alice, mine);
            if (theirs.Length > 0) game.Place(game.Bob, theirs);
            game.AddMana(game.Alice, "CRR");
            game.SetAgent(game.Alice, Bot(game.Alice, client));
            var flips = game.Record<CoinFlippedEvent>();
            await game.ResolveAsync();
            Assert.Equal(casts ? 1 : 0, flips.Count);
            Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task ABotWithAnEmptyLibraryDoesNotStakeTheGameOnADraw(bool client)
    {
        using var game = new TestGame(seed: Seed);
        var spell = game.Place(game.Alice, "Winter Sky", ZoneType.Hand);
        game.Place(game.Bob, "Llanowar Elves");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        game.AddMana(game.Alice, "R");
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        await game.ResolveAsync();
        Assert.Equal(0, game.Alice.Zones.Library.Count);
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    internal sealed class Replaces(Player flipper, Func<CoinFlipIntent, CoinFlipIntent> change) : IReplacementEffect<CoinFlipIntent>
    {
        public bool OneShot => false;
        public object? Tag => this;
        public bool Applies(CoinFlipIntent intent, IReadOnlyList<object> history) =>
            ReferenceEquals(intent.Flipper, flipper) && !history.Contains(this);
        public CoinFlipIntent Replace(CoinFlipIntent intent, IReadOnlyList<object> history) => change(intent);
    }

    // A seat that runs one action when it is asked for a mode, then answers as its script does.
    public class AtTheCall : DispatchProxy
    {
        private IPlayerAgent _inner = null!;
        private Action _onCall = null!;

        public static IPlayerAgent For(IPlayerAgent inner, Action onCall)
        {
            var proxy = SeatProxies.Over<AtTheCall>(inner);
            var self = (AtTheCall)(object)proxy;
            (self._inner, self._onCall) = (inner, onCall);
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name.StartsWith("ChooseMode", StringComparison.Ordinal)) _onCall();
            return method.Invoke(_inner, args);
        }
    }
}
