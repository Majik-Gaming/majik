using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// When a counter spell's recipients are decided: a group is picked as the spell resolves (CR 608.2c, 611.2c); each target
/// is checked then, and an illegal one is skipped (CR 608.2b); a spell or its copy acts for its own controller (CR 109.5,
/// 707.10).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class PutCountersSpellTimingTests
{
    private const string Group = "Basri's Solidarity";
    private const string Targets = "Gird for Battle";

    [Fact]
    public async Task AGroup_IsPickedAsTheSpellResolves()
    {
        using var game = NewGame(3);
        var stolen = Bear(game, game.Alice);
        var taken = Bear(game, game.Carol);
        await Cast(game, Group);

        var late = Bear(game, game.Alice);
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
            game.Services.Effects.Register(ControlEffects.Gain(taken, game.Alice));
        }
        await game.ResolveAsync();
        var after = Bear(game, game.Alice);

        Counters(late).Should().Be(1, "it was there as the spell resolved");
        Counters(after).Should().Be(0);
        Counters(stolen).Should().Be(0);
        Counters(taken).Should().Be(1);
    }

    // CR 702.16, 702.11: a group is not targeted, so protection and hexproof do not keep it out.
    [Fact]
    public async Task AGroup_IncludesACreatureWithProtectionFromTheSpellsColour()
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, "Black Knight");
        await Cast(game, Group);
        await game.ResolveAsync();

        Counters(knight).Should().Be(1);
    }

    // CR 704.5q: the pair is removed as state-based actions are next checked, after the whole placement.
    [Fact]
    public async Task ACounterPair_IsRemovedAfterThePlacement()
    {
        using var game = NewGame();
        var first = Bear(game, game.Alice);
        var second = Bear(game, game.Alice);
        using (game.Game.EnterScope())
        {
            first.Counters.Add(CounterType.MinusOneMinusOne, 1);
            second.Counters.Add(CounterType.MinusOneMinusOne, 1);
        }
        await Cast(game, Group);
        await game.ResolveAsync();

        foreach (var creature in new[] { first, second })
        {
            Counters(creature).Should().Be(0);
            creature.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ATargetThatLeft_IsSkipped_AndTheOthersStillGetTheirs(int leaving)
    {
        using var game = NewGame();
        var chosen = new[] { Bear(game, game.Alice), Bear(game, game.Alice) };
        var card = await Cast(game, Targets, chosen);
        using (game.Game.EnterScope())
            foreach (var creature in chosen.Take(leaving))
                game.Services.Zones.MoveCard(creature, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();

        foreach (var creature in chosen.Skip(leaving)) Counters(creature).Should().Be(1);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 115.6: "up to two" with none chosen resolves and does nothing.
    [Fact]
    public async Task UpToTwo_WithNoneChosen_Resolves()
    {
        using var game = NewGame();
        var bystander = Bear(game, game.Alice);
        var card = await Cast(game, Targets, []);
        await game.ResolveAsync();

        Counters(bystander).Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 115.1, 702.11b: an opponent's hexproof creature is not offered as a target.
    [Fact]
    [ExpectsContainedFault]
    public async Task AnOpponentsHexproofCreature_GetsNothingFromATargetedSpell()
    {
        using var game = NewGame();
        var scout = (Permanent)game.Place(game.Bob, "Gladecover Scout");
        game.Place(game.Alice, "Grizzly Bears");
        var card = (Card)game.Place(game.Alice, Targets, ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.Script(game.Alice).QueueTargets([scout]);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 614.16, 616.1: with two replacements each creature's controller chooses the order for each creature.
    [Theory]
    [InlineData(Group)]
    [InlineData(Targets)]
    public async Task TwoReplacements_AreOrderedForEachCreature(string name)
    {
        using var game = NewGame();
        var bears = new[] { Bear(game, game.Alice), Bear(game, game.Alice) };
        game.Place(game.Alice, "Hardened Scales");
        game.Place(game.Alice, "Doubling Season");
        game.Script(game.Alice).QueueReplacementOrder(0);
        game.Script(game.Alice).QueueReplacementOrder(1);
        await Cast(game, name, name == Targets ? bears : null);
        await game.ResolveAsync();

        game.Script(game.Alice).ReplacementOrdersAsked.Should().HaveCount(2, "one choice for each creature");
        bears.Select(Counters).Should().BeEquivalentTo([4, 3], "(1 + 1) * 2 for one, 1 * 2 + 1 for the other");
    }

    // CR 614.17: a prohibition for one creature leaves the others' counters.
    [Theory]
    [InlineData(Group)]
    [InlineData(Targets)]
    public async Task ACreatureThatCantHaveCounters_GetsNone_AndTheOtherDoes(string name)
    {
        using var game = NewGame();
        var bears = new[] { Bear(game, game.Alice), Bear(game, game.Alice) };
        game.Services.Replacements.Register<CounterAddIntent>(new ConditionalCounterAmountReplacement<CounterAddIntent>(
            Bear(game, game.Bob), CounterAmountChange.None, intent => ReferenceEquals(intent.Target, bears[0])));
        await Cast(game, name, name == Targets ? bears : null);
        await game.ResolveAsync();

        bears.Select(Counters).Should().Equal(0, 1);
    }

    // CR 603.2c: "one or more counters are put on a permanent" triggers once for each creature, not for each counter.
    [Theory]
    [InlineData("Strength of the Pack")]
    [InlineData(Targets)]
    public async Task APutOnTrigger_TriggersOnceForEachCreature(string name)
    {
        using var game = NewGame();
        var bears = new[] { Bear(game, game.Alice), Bear(game, game.Alice) };
        game.Place(game.Alice, "Animation Module");
        await Cast(game, name, name == Targets ? bears : null);
        game.AddMana(game.Alice, "GGGG");
        // Two answers for two triggers: a third would find the script empty.
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(permanent => permanent.IsToken).Should().Be(2);
    }

    // CR 601.2c: "each of up to two target creatures" is one use of "target", so one creature is not chosen twice.
    [Fact]
    [ExpectsContainedFault]
    public async Task OneCreature_IsNotChosenTwice()
    {
        using var game = NewGame();
        var bear = Bear(game, game.Alice);
        Bear(game, game.Alice);
        var card = (Card)game.Place(game.Alice, Targets, ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.Script(game.Alice).QueueTargets([bear, bear]);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 707.10, 109.5: the copy is its own controller's, with targets of its own.
    [Fact]
    public async Task ACopyWithNewTargets_PutsItsCountersForTheCopiesController()
    {
        using var game = NewGame();
        var mine = Bear(game, game.Alice);
        var theirs = Bear(game, game.Bob);
        game.Place(game.Bob, "Hardened Scales");
        await Cast(game, Targets, [mine]);
        var original = game.Services.Stack.Top!;
        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copier, original)).Should().BeTrue();
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueTargets([theirs]);
        await game.ResolveAsync();

        Counters(theirs).Should().Be(2, "Bob's creature takes the copy's counter, one more with Scales");
        Counters(mine).Should().Be(1);
    }

    // A fork taken with the spell on the stack resolves it for itself and leaves the game alone.
    [Fact]
    public async Task AForkWithTheSpellOnTheStack_GivesTheSameCounters()
    {
        using var game = NewGame();
        var bears = new[] { Bear(game, game.Alice), Bear(game, game.Alice) };
        game.Place(game.Alice, "Hardened Scales");
        await Cast(game, Group);

        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => agent, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        foreach (var bear in bears)
        {
            Counters((Permanent)fork.Game.TryGet(bear.Ref)!).Should().Be(2);
            Counters(bear).Should().Be(0, "the live game is unchanged");
        }
        await game.ResolveAsync();
        bears.Should().OnlyContain(bear => Counters(bear) == 2);
    }

    // A game saved with the spell on the stack and restored gives the same counters as the game that went on.
    [Fact]
    public async Task ASaveWithTheSpellOnTheStack_ReplaysToTheSameCounters()
    {
        const int seed = 350972447;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Group], Battlefield: ["Plains", "Plains", "Grizzly Bears", "Grizzly Bears"]),
            new Seat(Battlefield: ["Grizzly Bears"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.GetCards().Single(card => card.Name == Group);
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Next(prompts.Reader);
            while (live.LiveStack.Count == 0)
            {
                GameCommand command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                        ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(prompts.Reader);
            }
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var actual = await Finish(live, prompts.Reader, prompt);

            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Next(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(reader);
            }
            facade.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().OnlyContain(bear => Counters(bear) == 1);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null);
    }

    private static Permanent Bear(TestGame game, Majik.Core.Players.Player player) =>
        (Permanent)game.Place(player, "Grizzly Bears");

    private static int Counters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    private static async Task<Card> Cast(TestGame game, string name, Permanent[]? targets = null)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "GGGGWWWW");
        if (targets is not null) game.Script(game.Alice).QueueTargets(targets);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        return card;
    }
}
