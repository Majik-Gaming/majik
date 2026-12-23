using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A static bonus for a group, against the rest of the layer system (CR 613) and the state-based actions that follow it
/// (CR 704.5f, g): printed cards in real games. "Kongming, "Sleeping Dragon"" is "other creatures you control get
/// +1/+1", "Dread of Night" is "white creatures get -1/-1", "Urborg Shambler" is "other black creatures get -1/-1",
/// "Devil Dinosaur" is "other Dinosaurs you control get +1/+1 and have hexproof". Siege Mastodon is a white 3/5.
/// </summary>
public sealed class StaticBonusAnyGroupInAGameTests
{
    private const string Kongming = "Kongming, \"Sleeping Dragon\"";
    private const string Dread = "Dread of Night";
    private const string Shambler = "Urborg Shambler";
    private const string Devil = "Devil Dinosaur";
    private const string Mastodon = "Siege Mastodon";

    private static (int, int) Stats(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());

    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static void Register(TestGame game, ContinuousEffect effect) => game.Services.Effects.Register(effect);

    // CR 613.4b, 613.4c, 613.4d: what is set comes before what is changed, and the switch after both, whichever came first.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public void ASetSizeCountersAPumpAndASwitchApplyInTheirLayersWhicheverCameFirst(bool sourceFirst, int seats)
    {
        using var game = Seats(seats);
        if (sourceFirst) Put(game, game.Alice, Kongming);
        var creature = Put(game, game.Alice, Mastodon);
        Register(game, PtEffects.BecomesPt(creature, 0, 2));
        CountersService.Add(creature, CounterType.PlusOnePlusOne, 2);
        Register(game, PtEffects.PumpUntilEndOfTurn(creature, 3, 0));
        Register(game, PtEffects.SwitchPt(creature));
        if (!sourceFirst) Put(game, game.Alice, Kongming);

        Stats(creature).Should().Be((5, 6), "0/2 set, +2/+2 counters, +3/+0, +1/+1, then switched");
    }

    // CR 611.3a, 613.6: a creature joins and leaves the group as its colour and types are now.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ColourAndTypeChangesMoveACreatureInAndOutOfTheGroupAtOnce(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, Dread);
        Put(game, game.Alice, Devil);
        var theirs = game.Players.Skip(1).Select(p => Put(game, p, Mastodon)).ToList();
        var mine = Put(game, game.Alice, Mastodon);
        foreach (var c in theirs) Stats(c).Should().Be((2, 4), "white creatures of every player");

        Register(game, ColorEffects.BecomesColors(mine, [ManaColor.Blue], untilEndOfTurn: false));
        Stats(mine).Should().Be((3, 5), "it is blue now");
        mine.HasEffectiveKeyword("Hexproof").Should().BeFalse();
        Register(game, TypeEffects.AddSubtype(mine, CardSubtype.Dinosaur));
        Stats(mine).Should().Be((4, 6));
        mine.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        Register(game, TypeEffects.AddSubtype(theirs[0], CardSubtype.Dinosaur));
        theirs[0].HasEffectiveKeyword("Hexproof").Should().BeFalse("another player controls it");
        Register(game, ColorEffects.BecomesColors(mine, [ManaColor.White], untilEndOfTurn: false));
        Stats(mine).Should().Be((3, 5), "+1/+1 and -1/-1");
    }

    // CR 613.1d, 613.6: a land that becomes a creature is in the group in the same pass, and leaves it when it stops.
    [Fact]
    public void ALandThatBecomesACreatureJoinsTheGroupUntilTheEndOfTheTurn()
    {
        using var game = Seats(2);
        Put(game, game.Alice, Kongming);
        var land = Put(game, game.Alice, "Forest");
        Register(game, TypeEffects.AddType(land, CardType.Creature, untilEndOfTurn: true));
        Register(game, PtEffects.AnimatedBasePt(land, 2, 2));

        Stats(land).Should().Be((3, 3));
        game.Services.Effects.ExpireEndOfTurn();
        land.IsEffectivelyCreature().Should().BeFalse();
    }

    // CR 109.5: "other" leaves out only the source, so two copies change each other.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TwoCopiesOfAnOtherSourceEachChangeTheOtherOnly(int seats)
    {
        using var game = Seats(seats);
        var first = Put(game, game.Alice, Shambler);
        var (power, toughness) = Stats(first);
        var black = Put(game, game.Bob, "Walking Corpse");
        Stats(black).Should().Be((1, 1));
        var second = Put(game, game.Alice, Shambler);
        Stats(first).Should().Be((power - 1, toughness - 1));
        Stats(second).Should().Be((power - 1, toughness - 1));
        game.CheckStateBasedActions();
        black.Zone.Should().Be(ZoneType.Graveyard, "two bonuses of -1/-1 leave it no toughness (CR 704.5f)");
    }

    // CR 613.7: an ability removed from the source ends the bonus; a creature that loses its abilities keeps a keyword
    // the group gives later, not one it gave before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LosingAbilities(bool sourceFirst)
    {
        using var game = Seats(2);
        var creature = Put(game, game.Alice, Mastodon);
        Permanent? source = null;
        if (sourceFirst) source = Put(game, game.Alice, "Akroma's Devoted");
        Register(game, TypeEffects.AddSubtype(creature, CardSubtype.Cleric));
        Register(game, AbilityEffects.LoseAll(creature));
        source ??= Put(game, game.Alice, "Akroma's Devoted");

        creature.HasEffectiveKeyword("Vigilance").Should().Be(!sourceFirst, "layer 6 applies in timestamp order");

        var anthem = Put(game, game.Alice, Kongming);
        Stats(creature).Should().Be((4, 6), "a change of size is not in layer 6");
        Register(game, AbilityEffects.LoseAll(anthem));
        Stats(creature).Should().Be((3, 5), "the source has lost the ability");
        Register(game, AbilityEffects.LoseAll(source));
        creature.HasEffectiveKeyword("Vigilance").Should().BeFalse();
    }

    // CR 109.5, 611.3a: the group follows the current controller of the creature and of the source.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AChangeOfControlOfTheCreatureAndOfTheSourceMovesTheBonus(int seats)
    {
        using var game = Seats(seats);
        var source = Put(game, game.Alice, Kongming);
        var mine = Put(game, game.Alice, Mastodon);
        var theirs = Put(game, game.Bob, Mastodon);
        var others = game.Players.Skip(2).Select(p => Put(game, p, Mastodon)).ToList();

        Register(game, ControlEffects.Gain(mine, game.Bob));
        Stats(mine).Should().Be((3, 5));
        Register(game, ControlEffects.Gain(source, game.Bob));
        Stats(mine).Should().Be((4, 6));
        Stats(theirs).Should().Be((4, 6));
        foreach (var c in others) Stats(c).Should().Be((3, 5));
    }

    // CR 704.5g: damage that was not lethal becomes lethal when the source leaves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void DamageMarkedOnACreatureIsLethalWhenTheBonusEnds(int seats)
    {
        using var game = Seats(seats);
        var source = Put(game, game.Alice, Kongming);
        var creature = Put(game, game.Alice, Mastodon);
        DamageFunnel.Deal(creature, 5, Put(game, game.Bob, "Grizzly Bears"), events: game.Services.EventBus);
        creature.MarkedDamage.Should().Be(5);
        game.CheckStateBasedActions();
        creature.Zone.Should().Be(ZoneType.Battlefield, "5 damage on a 4/6");

        ScenarioKit.Leave(game, source);
        game.CheckStateBasedActions();
        creature.Zone.Should().Be(ZoneType.Graveyard, "5 damage on a 3/5 (CR 704.5g)");
    }

    // CR 800.4a: the source leaves with its player, and the group loses the bonus at once.
    [Fact]
    public void APlayerWhoLeavesTakesTheBonusWithThem()
    {
        using var game = Seats(4);
        Put(game, game.Alice, Dread);
        var theirs = Put(game, game.Bob, Mastodon);
        Stats(theirs).Should().Be((2, 4));
        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        Stats(theirs).Should().Be((3, 5));
    }

    // A fork and a fork of the fork hold the same bonus, taken with the source on the stack and after it resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkAndItsForkResolveTheSourceAsTheGameDoes(int seats)
    {
        using var game = Seats(seats);
        var creature = Put(game, game.Alice, Mastodon);
        var card = await ScenarioKit.Cast(game, game.Alice, Kongming, "2WW");

        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.StackCopyIssues.Should().BeEmpty();
        var again = SandboxGame.From([.. game.Players.Select(p => fork.State.PlayerMap[p])], new GameRandom(7),
            _ => new ScriptedAgent { PlainAnswers = true }, fork.Game.Services.Stack, fork.Game.Services.TurnState,
            EmbeddedCardRepository.Shared);

        foreach (var (world, id) in new[] { (fork, creature.InstanceId), (again, creature.InstanceId) })
        {
            using (world.Driver.Open()) await world.Driver.PriorityRoundAsync();
            var copy = (Permanent)world.State.CardMap[id];
            Stats(copy).Should().Be((4, 6));
            Stats((Permanent)world.State.CardMap[card.InstanceId]).Should().NotBe((0, 0));
        }
        Stats(creature).Should().Be((3, 5), "the game has not resolved it yet");
        await game.ResolveAsync();
        Stats(creature).Should().Be((4, 6));
    }

    // A saved game replays the source's cast to the same board.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASavedGameReplaysTheBonus(int seats)
    {
        const int seed = 352461;
        GameFacade Table()
        {
            var alice = new Seat(Hand: [Kongming], Battlefield: [Mastodon, "Plains", "Plains", "Plains", "Plains"]);
            var other = new Seat(Battlefield: [Mastodon]);
            return seats == 4
                ? LiveTable.Create(alice, other, other, other).Facade
                : LiveTable.Create(alice, other).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var card = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == Kongming);
        var creature = (Permanent)live.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Mastodon);
        var question = await Next(prompts);
        while (Stats(creature) != (4, 6))
        {
            var command = question.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true ? LiveTable.Cast(card)
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            await live.SubmitAsync(command with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
            question = await Next(prompts);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Table).WaitAsync(HangGuard.Bound);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        var copied = (Permanent)replay.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Mastodon);
        Stats(copied).Should().Be((4, 6));

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}
