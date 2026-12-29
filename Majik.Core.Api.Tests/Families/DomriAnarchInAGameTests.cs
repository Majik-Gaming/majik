using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Domri, Anarch of Bolas in whole games: the colour of the +1's mana, the creature spells it keeps from being countered
/// this turn (CR 101.2, 514.2) and the −2's fight (CR 701.14).
/// </summary>
[Trait("Category", "Guard")]
public sealed class DomriAnarchInAGameTests
{
    private const string Domri = "Domri, Anarch of Bolas";
    private const string Bears = "Grizzly Bears";

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<Permanent> EnterDomri(TestGame game, Player player)
    {
        var domri = (Permanent)await game.EnterAsync(player, Domri);
        game.SetTurn(player);
        return domri;
    }

    private static Task<bool> Activate(TestGame game, Player player, Permanent walker, int change) =>
        game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == change), []));

    private static async Task<Permanent> PlusOne(TestGame game, Player player)
    {
        var domri = await EnterDomri(game, player);
        (await Activate(game, player, domri, 1)).Should().BeTrue();
        await game.ResolveAsync();
        return domri;
    }

    private static Majik.Core.Spells.Spell Top(TestGame game) => (Majik.Core.Spells.Spell)game.Services.Stack.Top!;

    /// <summary><paramref name="caster"/> casts <paramref name="name"/> and <paramref name="other"/> counters it.</summary>
    private static async Task<Card> CastIntoACounter(
        TestGame game, Player caster, Player other, string name, string mana)
    {
        var card = await ScenarioKit.Cast(game, caster, name, mana);
        await ScenarioKit.Cast(game, other, "Counterspell", "UU", Top(game));
        await game.ResolveAsync();
        return card;
    }

    [Theory]
    [InlineData(ManaColor.Red)]
    [InlineData(ManaColor.Green)]
    public async Task PlusOne_AsksForRedOrGreenAsItResolves_AndTheManaEmptiesWithTheStep(ManaColor color)
    {
        using var game = new TestGame();
        var domri = await EnterDomri(game, game.Alice);
        var offered = new List<object>();
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            offered.AddRange(candidates);
            return [color];
        });

        (await Activate(game, game.Alice, domri, 1)).Should().BeTrue();

        domri.GetEffectiveLoyalty().Should().Be(4);
        game.Services.Stack.Count.Should().Be(1, "a loyalty ability is no mana ability (CR 605.1a)");
        offered.Should().BeEmpty("the color is chosen on resolution (CR 608.2d)");
        await game.ResolveAsync();

        offered.Should().Equal(ManaColor.Red, ManaColor.Green);
        game.Alice.ManaPool.Total.Should().Be(1);
        game.Alice.ManaPool.CanPay(ManaCost.OfType(color, 1)).Should().BeTrue();
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        game.Alice.ManaPool.Total.Should().Be(0, "CR 106.4");
    }

    [Fact]
    public async Task ACreatureSpellPaidWithOtherMana_IsTargetedByACounterspell_AndResolves()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        game.Alice.EmptyManaPool();

        var card = await ScenarioKit.Cast(game, game.Alice, Bears, "1G");
        var spell = Top(game);
        var counter = await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();

        counter.Zone.Should().Be(ZoneType.Graveyard, "it was cast and resolved (CR 101.2)");
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ANoncreatureSpellAndAnOpponentsCreatureSpell_AreStillCountered()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);

        var yours = await CastIntoACounter(game, game.Alice, game.Bob, "Divination", "2U");
        var theirs = await CastIntoACounter(game, game.Bob, game.Alice, "Ambush Viper", "1G");

        yours.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACreatureSpellAlreadyOnTheStack_IsCovered()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = await ScenarioKit.Cast(game, game.Alice, Bears, "1G");
        var spell = Top(game);
        var rally = Rally(game, game.Alice);
        (await game.CastAsync(game.Alice, rally)).Should().BeTrue();
        Majik.Core.Rules.CounterRules.CanBeCountered(spell).Should().BeTrue("the effect has not happened yet");

        await ResolveTop(game);

        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ACopyOfYourCreatureSpell_WasNotCast_AndIsCountered()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        game.Alice.EmptyManaPool();
        var card = await ScenarioKit.Cast(game, game.Alice, Bears, "1G");
        var original = Top(game);
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Alice);
        var copy = Top(game);
        copy.IsCopy.Should().BeTrue();

        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", copy);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == Bears).Should().ContainSingle()
            .Which.Should().BeSameAs(card, "the copy was countered (CR 707.10)");
    }

    [Fact]
    public async Task AnArtifactCreatureSpellIsCovered_AndACreatureCardCastAsItsAdventureIsNot()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);

        var thopter = await CastIntoACounter(game, game.Alice, game.Bob, "Ornithopter", "");
        thopter.Zone.Should().Be(ZoneType.Battlefield);

        var giant = (Card)game.Place(game.Alice, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(
            giant, [], AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)))).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", Top(game));
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Graveyard, "Stomp is no creature spell (CR 716.3)");
        game.Bob.LifeTotal.Should().Be(20);
    }

    // The engine has no effect that gives a player control of another's spell, so the record of casts is written by hand.
    [Fact]
    public async Task YourCreatureSpellUnderAnOpponentsControl_IsStillCovered()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        var card = (Card)game.Game.CreateCard(game.Bob, Bears);
        var spell = game.PushSpell(game.Bob, card);
        Majik.Core.Rules.CounterRules.CanBeCountered(spell).Should().BeTrue("Bob cast nothing that is protected");

        game.Services.TurnState.RecordSpellCast(game.Alice, new HashSet<ManaColor>(), spell: card.Ref);

        using (game.Game.EnterScope())
            Majik.Core.Rules.CounterRules.CanBeCountered(spell).Should().BeFalse("Alice cast it (CR 109.5)");
    }

    [Fact]
    public async Task TheEffectOutlivesDomri_AndEndsInTheCleanupStep()
    {
        using var game = new TestGame();
        var domri = await PlusOne(game, game.Alice);
        ScenarioKit.Leave(game, domri);

        (await CastIntoACounter(game, game.Alice, game.Bob, Bears, "1G")).Zone.Should().Be(ZoneType.Battlefield);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        game.SetTurn(game.Alice, turn: 2);

        (await CastIntoACounter(game, game.Alice, game.Bob, Bears, "1G")).Zone.Should().Be(ZoneType.Graveyard, "CR 514.2");
    }

    [Fact]
    public async Task CounteringThePlusOne_GivesNeitherManaNorProtection()
    {
        using var game = new TestGame();
        var domri = await EnterDomri(game, game.Alice);
        (await Activate(game, game.Alice, domri, 1)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(0);
        (await CastIntoACounter(game, game.Alice, game.Bob, Bears, "1G")).Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task EachPlayersEffectCoversTheirOwnSpells_AndOneLeavingKeepsTheOthers(int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        var other = game.Players[seats - 1];
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            (await game.CastAsync(player, Rally(game, player))).Should().BeTrue();
            await game.ResolveAsync();
        }

        // Flash creatures, so that a player who is not the active one can cast them.
        (await CastIntoACounter(game, game.Alice, game.Bob, "Ambush Viper", "1G")).Zone.Should().Be(ZoneType.Battlefield);
        (await CastIntoACounter(game, game.Bob, game.Alice, "Ambush Viper", "1G")).Zone.Should().Be(ZoneType.Battlefield);
        if (seats == 2) return;

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        (await CastIntoACounter(game, game.Bob, other, "Ambush Viper", "1G")).Zone.Should().Be(ZoneType.Battlefield);
        (await CastIntoACounter(game, other, game.Bob, "Ambush Viper", "1G")).Zone.Should().Be(ZoneType.Graveyard,
            "that player has no such effect (CR 109.5)");
    }

    [Fact]
    public async Task AForkKeepsTheEffect_AndAnEffectMadeInTheForkStaysThere()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        var fork = Fork(game);
        using (fork.UncheckedDriver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            var bob = fork.State.PlayerFor(game.Bob);
            var store = Majik.Core.Rules.CastingRestrictions.Running;
            store.UncounterableCasts.Should().ContainSingle().Which.Should().Be((alice.Id, CardType.Creature));
            Majik.Core.Rules.CastingRestrictions.AddUncounterableCastsForTurn(bob, CardType.Artifact);
        }

        using (game.Game.EnterScope())
            Majik.Core.Rules.CastingRestrictions.Running.UncounterableCasts.Should().ContainSingle();
    }

    /// <summary>The counterspell is on the stack over the covered spell when the game is copied, and copied again.</summary>
    [Fact]
    public async Task AForkAndANestedFork_ResolveTheCoveredSpellUnderACounterspell()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        var bears = await ScenarioKit.Cast(game, game.Alice, Bears, "1G");
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", Top(game));

        var fork = Fork(game);
        var nested = Copy(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            copy.State.IsComplete.Should().BeTrue();
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            copy.State.CardMap[bears.InstanceId].Zone.Should().Be(ZoneType.Battlefield, "the copy has the effect and the cast");
            game.Services.Stack.Count.Should().Be(2, "the original game goes on by itself");
        }

        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ACounterspellsOtherEffectStillHappens()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        var bears = await ScenarioKit.Cast(game, game.Alice, Bears, "1G");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        var hand = game.Bob.Zones.Hand.Count;

        await ScenarioKit.Cast(game, game.Bob, "Exclude", "2U", Top(game));
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield, "CR 101.2");
        game.Bob.Zones.Hand.Count.Should().Be(hand + 1, "Exclude had a legal target, so its card is drawn");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CounterUnlessItsControllerPays_IsACounter(bool covered)
    {
        using var game = new TestGame();
        if (covered) await PlusOne(game, game.Alice);
        game.Alice.EmptyManaPool();
        game.SetTurn(game.Alice);
        var bears = await ScenarioKit.Cast(game, game.Alice, Bears, "1G");

        await ScenarioKit.Cast(game, game.Bob, "Mana Leak", "1U", Top(game));
        await game.ResolveAsync();

        bears.Zone.Should().Be(covered ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    /// <summary>One Forest and Grizzly Bears: the bot can cast it only with the mana of the +1.</summary>
    [Fact]
    public async Task ABotTakesThePlusOne_AndSpendsItsMana()
    {
        var t = LiveTable.Create(new Seat(Hand: [Bears], Battlefield: [Domri, "Forest"]), new Seat());
        using var facade = t.Facade;
        var inner = new Majik.Bot.BotPlayerAgent(
            t.Alice, new Majik.Bot.BotConfig("Burn", Strategy: "heuristic", RandomSeed: 1));
        var bot = SeatProxies.Over<BotNeverPaysItsLastLifeForManaInAGameTests.KeepsItsHand>(inner);
        ((BotNeverPaysItsLastLifeForManaInAGameTests.KeepsItsHand)(object)bot).Inner = inner;
        facade.ReplaceAliceAgent(bot);
        var bears = t.In(t.Alice, ZoneType.Hand, Bears);

        await t.RunAsync(_ => null, maxTurns: 1);

        t.Problems.Should().BeEmpty();
        ((Permanent)t.In(t.Alice, ZoneType.Battlefield, Domri)).GetEffectiveLoyalty().Should().Be(4);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task VeilOfSummer_KeepsItsControllersSpellsFromBeingCountered()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        // Veil of Summer is not playable yet (its line is unproved), so its resolution is called as it stands.
        using (game.Game.EnterScope())
            Majik.Core.CardData.Factories.VeilOfSummerFactory.ResolveAsync(game.Alice, game.Services.TurnState, game.Services.Effects, ResolutionContext.Legacy).Sync();

        (await CastIntoACounter(game, game.Alice, game.Bob, "Ornithopter", "")).Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ABotDoesNotAimACounterspellAtACoveredSpell()
    {
        using var game = new TestGame();
        await PlusOne(game, game.Alice);
        await ScenarioKit.Cast(game, game.Alice, Bears, "1G");

        using (game.Game.EnterScope())
        {
            TargetPoolDefaults.IsCounterable(Top(game)).Should().BeFalse();
            var card = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
            var resolve = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, game.Services)!;
            var counterspell = resolve(card, game.Bob, game.Services.Stack)!;
            TargetPoolDefaults.HasOpposingStackTarget(counterspell, game.Context(game.Bob)).Should().BeFalse();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public async Task MinusTwo_FightsOneOfYoursWithOneOfTheirs_EvenAsDomriDies(int loyaltyBefore)
    {
        using var game = new TestGame();
        var domri = await EnterDomri(game, game.Alice);
        using (game.Game.EnterScope()) domri.Counters.Remove(CounterType.Loyalty, 3 - loyaltyBefore);
        var mine = Put(game, game.Alice, Bears);
        var theirs = Put(game, game.Bob, "Craw Wurm");
        mine.GetEffectivePower().Should().Be(3, "+1/+0");
        theirs.GetEffectivePower().Should().Be(6, "not an opponent's");
        game.Script(game.Alice).QueueTargets([mine]);
        game.Script(game.Alice).QueueTargets([theirs]);

        var activated = await Activate(game, game.Alice, domri, -2);

        activated.Should().Be(loyaltyBefore >= 2, "CR 606.6");
        if (!activated) return;
        await game.ResolveAsync();
        domri.Zone.Should().Be(ZoneType.Graveyard, "CR 704.5i");
        theirs.MarkedDamage.Should().Be(2, "the anthem left with Domri (CR 113.7a, 608.2h)");
        mine.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>The game is saved with the +1 on the stack; the replay has it there too, and ends the same.</summary>
    [Fact]
    public async Task ThePlusOneOnTheStack_SurvivesSaveAndReplay()
    {
        const int seed = 6065;
        GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [Domri]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var walker = live.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Domri);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var activated = false;
            var prompt = await Read(prompts.Reader);
            while (!activated || live.LiveStack.Count == 0)
            {
                GameCommand command;
                if (!activated && prompt.PlayerId == live.Alice.Id
                    && prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == walker.InstanceId) == true)
                {
                    command = new ActivateLoyaltyAbilityCommand(walker.InstanceId,
                        walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1).Id);
                    activated = true;
                }
                else command = SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position, _ => { }, stop.Token).WaitAsync(HangGuard.Bound);

            replay.LiveStack.Count.Should().Be(1);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    // The same sentence on an instant, to put the effect where no loyalty ability can be (CR 606.3).
    private static Card Rally(TestGame game, Player player)
    {
        var rally = (Card)DefinitionBuild.Build(CardDefinition.Instant("Rally Fixture", "{0}")
            .Spell(static _ => { }, new EffectDef.SpellsYouCastCannotBeCounteredThisTurn(CardType.Creature))
            .Build(), player);
        game.Place(player, rally, ZoneType.Hand);
        return rally;
    }

    private static SandboxGame Fork(TestGame game) => Copy(game.Game);

    private static SandboxGame Copy(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(1),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
        Majik.Core.CardData.EmbeddedCardRepository.Shared);

    // The spell on top resolves and the rest of the stack stays.
    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}
