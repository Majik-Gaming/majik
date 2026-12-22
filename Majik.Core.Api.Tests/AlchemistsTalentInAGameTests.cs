using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Alchemist's Talent as a player's game builds it: by name, from its definition. CR 716: an enter ability, two
/// level bars, the Treasure mana grant of level 2 and the cast trigger of level 3.
/// </summary>
public sealed class AlchemistsTalentInAGameTests
{
    private const string Talent = "Alchemist's Talent";
    private const string Level2 = "{1}{R}: Level 2";
    private const string Level3 = "{4}{R}: Level 3";

    [Fact]
    public void APlayersGameAdmitsIt()
    {
        using var game = new TestGame(playersGame: true);
        CardImplementation.RefusalOf(game.Game.CreateCard(game.Alice, Talent)).Should().BeNull();
    }

    // CR 111.10a, 603.6a: cast from hand, its trigger makes two tapped Treasures for its controller.
    [Fact]
    [Validates(Talent, 1)]
    public async Task CastingItMakesTwoTappedTreasures()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Talent, ZoneType.Hand);
        game.AddMana(game.Alice, "3R");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        var talent = (Permanent)card;
        talent.ClassState!.CurrentLevel.Should().Be(1);
        Treasures(game.Alice).Should().HaveCount(2).And.OnlyContain(t => t.IsToken && t.IsTapped);
        Treasures(game.Bob).Should().BeEmpty();
    }

    // CR 707.2, 716.2b: a token copy of the Class enters at level 1 and its own enter trigger makes two more.
    [Fact]
    [Validates(Talent, 1)]
    public async Task ATokenCopyOfItEntersAtLevelOneAndMakesTwoMore()
    {
        using var game = new TestGame();
        var talent = await Enter(game);
        await LevelUp(game, talent, Level2, "1R");

        var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(talent, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();

        ((Permanent)copy).ClassState!.CurrentLevel.Should().Be(1);
        talent.ClassState!.CurrentLevel.Should().Be(2);
        Treasures(game.Alice).Should().HaveCount(4);
    }

    // CR 716.2a, 716.4: {1}{R} once, at sorcery timing, from level 1.
    [Fact]
    [Validates(Talent, 2)]
    public async Task LevelTwoIsPaidOnceAtSorcerySpeed()
    {
        using var game = new TestGame();
        var talent = await Enter(game);
        var bar = Bar(talent, Level2);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "1R");
        (await game.ActivateAsync(game.Alice, bar)).Should().BeFalse("it is not her turn");
        talent.ClassState!.CurrentLevel.Should().Be(1);

        game.SetTurn(game.Alice);
        (await game.ActivateAsync(game.Alice, bar)).Should().BeTrue();
        talent.ClassState.CurrentLevel.Should().Be(1, "the level comes as the ability resolves");
        await game.ResolveAsync();

        talent.ClassState.CurrentLevel.Should().Be(2);
        game.AddMana(game.Alice, "1R");
        (await game.ActivateAsync(game.Alice, bar)).Should().BeFalse("a level is not gained twice");
    }

    // CR 605.1a, 613.1f, 716.2a: from level 2 its controller's Treasures make two mana of one color.
    [Fact]
    [Validates(Talent, 3)]
    public async Task FromLevelTwoYourTreasuresMakeTwoOfOneColor()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var talent = await Enter(game);
        var yours = Treasures(game.Alice)[0];
        yours.Untap();
        var theirs = NewTreasure(game, game.Bob);
        Doubles(yours).Should().BeEmpty("the Class is level 1");

        await LevelUp(game, talent, Level2, "1R");

        Doubles(yours).Should().HaveCount(5);
        foreach (var other in new[] { theirs, NewTreasure(game, game.Carol), NewTreasure(game, game.Players[3]) })
            Doubles(other).Should().BeEmpty("only Treasures you control have it");
        await Tap(game, game.Alice, yours, "GG");
        game.Alice.ManaPool.Units.Select(u => u.Color).Should().Equal(ManaColor.Green, ManaColor.Green);
        yours.Zone.Should().NotBe(ZoneType.Battlefield, "sacrificing it is a cost");
    }

    [Fact]
    [Validates(Talent, 3)]
    public async Task TheGrantEndsWhenTheClassLeaves()
    {
        using var game = new TestGame();
        var talent = await Enter(game);
        await LevelUp(game, talent, Level2, "1R");
        var treasure = NewTreasure(game, game.Alice);
        Doubles(treasure).Should().HaveCount(5);

        game.Leave(talent, ZoneType.Exile);

        Doubles(treasure).Should().BeEmpty();
    }

    // CR 716.2a, 716.4: {4}{R} only from level 2.
    [Fact]
    [Validates(Talent, 4)]
    public async Task LevelThreeIsPaidOnlyFromLevelTwo()
    {
        using var game = new TestGame();
        var talent = await Enter(game);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4R");
        (await game.ActivateAsync(game.Alice, Bar(talent, Level3))).Should().BeFalse();
        talent.ClassState!.CurrentLevel.Should().Be(1);
        game.Alice.EmptyManaPool();

        await LevelUp(game, talent, Level2, "1R");
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "4R");
        (await game.ActivateAsync(game.Alice, Bar(talent, Level3))).Should().BeFalse("it is not her turn");
        game.Alice.EmptyManaPool();
        await LevelUp(game, talent, Level3, "4R");

        talent.ClassState.CurrentLevel.Should().Be(3);
    }

    // CR 601.2h, 603.4, 608.2h: a spell paid with mana from a Treasure deals its mana value to each opponent.
    [Fact]
    [Validates(Talent, 5)]
    public async Task ASpellPaidWithTreasureManaBurnsEachOpponent()
    {
        using var game = new TestGame(carol: new(), dave: new());
        await LevelThree(game);
        await Tap(game, game.Alice, NewTreasure(game, game.Alice), "GG");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 18, 18, 18);
    }

    [Fact]
    [Validates(Talent, 5)]
    public async Task ASpellPaidWithoutTreasureManaBurnsNoOne()
    {
        using var game = new TestGame();
        await LevelThree(game);
        game.AddMana(game.Alice, "1G");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 20);
    }

    // CR 616.1: the damaged player orders the replacements on their own damage.
    [Theory]
    [Validates(Talent, 5)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TheDamagedPlayerOrdersTheReplacementsOnTheirDamage(int order)
    {
        using var game = new TestGame(carol: new());
        await LevelThree(game);
        BurnReplacements(game);
        game.Script(game.Bob).QueueReplacementOrder(order);

        await CastBearsWithTreasure(game);
        await game.ResolveAsync();

        var asked = game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle().Subject;
        asked.Should().HaveCount(2);
        // Doubling 2 then preventing 1 takes 3; preventing 1 then doubling takes 2.
        game.Bob.LifeTotal.Should().BeOneOf(17, 18);
        game.Carol.LifeTotal.Should().Be(16);
    }

    // CR 800.4a: an opponent who leaves while ordering the replacements takes no damage; the others still do.
    [Fact]
    [Validates(Talent, 5)]
    public async Task AnOpponentWhoConcedesDuringTheChoiceTakesNoDamage()
    {
        using var game = new TestGame(carol: new());
        await LevelThree(game);
        BurnReplacements(game);
        var asked = false;
        game.SetAgent(game.Bob, ConcedingAgent.For(game.Script(game.Bob), () =>
        {
            asked = true;
            game.Game.Leave(game.Bob, Majik.Core.Game.LeaveReason.Conceded);
        }));

        await CastBearsWithTreasure(game);
        await game.ResolveAsync();

        asked.Should().BeTrue("Bob was ordering the replacements");
        game.Bob.LifeTotal.Should().Be(20);
        game.Carol.LifeTotal.Should().Be(16);
    }

    // The entry trigger on the stack resolves the same in the live game, a copy of it, a copy of that copy, and
    // the game replayed from a save.
    [Fact]
    public async Task AStackedEnterTriggerSurvivesForksAndSaveAndReplay()
    {
        const int seed = 7163;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Talent], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Talent);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id
                    && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? new CastSpellCommand(card.InstanceId, [], null, null)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand([])
                        : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            var nested = SandboxGame.From(fork.State.Players, new GameRandom(seed),
                _ => new ScriptedAgent { PlainAnswers = true }, liveStack: fork.State.Stack);
            foreach (var copy in new[] { nested, fork })
            {
                using (copy.Driver.Open())
                    await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
                MadeTreasures(copy.State.Players[0]).Should().Be(2);
            }
            MadeTreasures(live.Alice).Should().Be(0, "the copies share nothing with the live game");

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            replay.LiveStack.Top.Should().BeAssignableTo<ITriggeredAbility>();
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;

            var actual = await Finish(live, prompts.Reader, prompt);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static int MadeTreasures(Player player) => Treasures(player).Count;

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(reader);
            }
            MadeTreasures(facade.Seats[0]).Should().Be(2);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    private static void BurnReplacements(TestGame game)
    {
        game.Place(game.Alice, "Furnace of Rath");
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.Target, game.Bob),
            (intent, _) => intent with { Amount = intent.Amount - 1 }));
    }

    private static async Task CastBearsWithTreasure(TestGame game)
    {
        await Tap(game, game.Alice, NewTreasure(game, game.Alice), "GG");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
    }

    private static async Task<Permanent> Enter(TestGame game)
    {
        var talent = (Permanent)await game.EnterAsync(game.Alice, Talent);
        await game.ResolveAsync();
        return talent;
    }

    private static async Task LevelThree(TestGame game)
    {
        var talent = await Enter(game);
        await LevelUp(game, talent, Level2, "1R");
        await LevelUp(game, talent, Level3, "4R");
    }

    private static async Task LevelUp(TestGame game, Permanent talent, string bar, string mana)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Bar(talent, bar))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static ActivatedAbility Bar(Permanent talent, string bar) =>
        talent.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == bar);

    private static List<Permanent> Treasures(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == "Treasure")];

    private static Permanent NewTreasure(TestGame game, Player player) =>
        (Permanent)Majik.Core.Tokens.TokenFactory.CreateTreasure(player, game.Services.Zones);

    private static IManaAbility[] Doubles(Permanent card) =>
        [.. card.Abilities.OfType<IManaAbility>().Where(a => a.ManaGenerated.TotalValue == 2)];

    private static async Task Tap(TestGame game, Player player, Permanent card, string mana)
    {
        var wanted = ManaCost.Parse(mana);
        var ability = card.Abilities.OfType<IManaAbility>().First(a => a.ManaGenerated.Equals(wanted));
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(card, ability))).Should().BeTrue();
    }

    private static async Task PutTriggers(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
    }

    private static int[] Lives(TestGame game) => [.. game.Players.Select(p => p.LifeTotal)];

    // A seat that runs one action when it is asked to order replacements, then answers as its script does.
    public class ConcedingAgent : DispatchProxy
    {
        private IPlayerAgent _inner = null!;
        private Action _onOrder = null!;

        public static IPlayerAgent For(IPlayerAgent inner, Action onOrder)
        {
            var proxy = Create<IPlayerAgent, ConcedingAgent>();
            var self = (ConcedingAgent)(object)proxy;
            self._inner = inner;
            self._onOrder = onOrder;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IPlayerAgent.ChooseReplacementOrderAsync)) _onOrder();
            return method.Invoke(_inner, args);
        }
    }
}
