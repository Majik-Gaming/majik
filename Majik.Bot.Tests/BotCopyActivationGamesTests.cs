using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

/// <summary>Project item 352985343: what the bot does with "[this] becomes a copy of target X until end of turn"
/// (<see cref="CopyActivationPolicy"/>), in turns where every seat is a bot, at two and four seats.</summary>
public sealed class BotCopyActivationGamesTests(ITestOutputHelper output)
{
    private const string Mirror = "Mirage Mirror";
    private const string Man = "Impossible Man";
    private const string Planet = "Shore Leave Planet";

    private static readonly string[] Library = [.. Enumerable.Repeat("Island", 12)];

    private sealed record Copying(StepStateType? Step, string Target);

    // Every seat is a bot, each with a library of lands it can only play out.
    private static TestGame Table(int seats)
    {
        TestSeat Seat() => new(Deck: Library);
        var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players)
            game.SetAgent(player, BotSeat.Create(player, "Default", 1));
        return game;
    }

    private static Permanent Put(TestGame game, Player player, string name, int count = 1)
    {
        Permanent last = null!;
        for (var i = 0; i < count; i++)
        {
            last = (Permanent)game.Place(player, name);
            last.ClearSummoningSickness();
        }
        return last;
    }

    // What is on the stack names the printed ability it came from.
    private static bool IsCopying(IActivatedAbility ability) =>
        ability is ActivatedAbility activated && CopyActivationPolicy.Judges(activated.AsPrinted());

    private static List<Copying> Copies(TestGame game, Permanent source)
    {
        var made = new List<Copying>();
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, source) && IsCopying(e.Ability))
                made.Add(new(game.Context().CurrentPhase,
                    ((ActivatedAbility)e.Ability).ChosenTargets.SelectMany(t => t).OfType<Permanent>().Single().Name));
        });
        return made;
    }

    public static TheoryData<string, int> EachCard()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in new[] { Mirror, Man, Planet })
        foreach (var seats in new[] { 2, 4 })
            data.Add(card, seats);
        return data;
    }

    // Mana for four copies: one is made, since the copy has not the ability any more and none is made in response.
    [Theory]
    [MemberData(nameof(EachCard))]
    public async Task TheBotCopiesItsBiggerCreatureOnceAndAttacksWithIt(string card, int seats)
    {
        using var game = Table(seats);
        var source = Put(game, game.Alice, card);
        Put(game, game.Alice, "Colossal Dreadmaw");
        Put(game, game.Alice, "Island", 20);
        var made = Copies(game, source);
        var before = game.Players.Sum(p => p.LifeTotal);

        await game.RunTurnAsync(game.Alice);

        made.Should().Equal(new Copying(StepStateType.PreCombatMain, "Colossal Dreadmaw"));
        game.Players.Sum(p => p.LifeTotal).Should().Be(before - 12, "both 6/6 creatures attacked");
        game.Services.Effects.Compute(source).Name.Should().Be(card, "the copy ended");
    }

    // The Planet needs five mana: with four other lands (one drawn and played) it would have to tap itself, and a tapped creature attacks no one.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandDoesNotPayForItsOwnCopyAndStayTapped(int seats)
    {
        using var game = Table(seats);
        var planet = Put(game, game.Alice, Planet);
        Put(game, game.Alice, "Colossal Dreadmaw");
        Put(game, game.Alice, "Island", 3);
        var made = Copies(game, planet);
        await game.RunTurnAsync(game.Alice);
        made.Should().BeEmpty();
    }

    // Nothing of its own, a creature that cannot attack, one smaller than it is, and another player's creature.
    [Theory]
    [InlineData(Mirror, null, 2)]
    [InlineData(Mirror, null, 4)]
    [InlineData(Mirror, "Wall of Stone", 2)]
    [InlineData(Mirror, "Wall of Stone", 4)]
    [InlineData(Man, "Memnite", 4)]
    [InlineData(Mirror, "Birds of Paradise", 2)]
    [InlineData(Man, "Memnite", 2)]
    public async Task TheBotKeepsItsManaWhenNothingIsBetter(string card, string? own, int seats)
    {
        using var game = Table(seats);
        var source = Put(game, game.Alice, card);
        if (own is not null) Put(game, game.Alice, own);
        foreach (var other in game.Players.Where(p => p != game.Alice)) Put(game, other, "Colossal Dreadmaw").Tap();
        Put(game, game.Alice, "Island", 6);
        var made = Copies(game, source);
        await game.RunTurnAsync(game.Alice);
        made.Should().BeEmpty();
    }

    // CR 704.5j: a copy of its own legend would leave one of the two, so the smaller creature is copied; a copy with its own
    // name, or one that isn't legendary, may take the legend.
    [Theory]
    [InlineData(Mirror, "Hill Giant", 2)]
    [InlineData(Mirror, "Hill Giant", 4)]
    [InlineData(Man, "Ghalta, Primal Hunger", 2)]
    [InlineData(Planet, "Ghalta, Primal Hunger", 4)]
    public async Task TheBotLosesNoLegendToItsCopy(string card, string copied, int seats)
    {
        using var game = Table(seats);
        var source = Put(game, game.Alice, card);
        var legend = Put(game, game.Alice, "Ghalta, Primal Hunger");
        Put(game, game.Alice, "Hill Giant");
        Put(game, game.Alice, "Island", 8);
        var made = Copies(game, source);
        await game.RunTurnAsync(game.Alice);
        made.Select(m => m.Target).Should().Equal(copied);
        legend.Zone.Should().Be(ZoneType.Battlefield);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    // On another player's turn the copy is made to block, once attackers are declared, and only by the player attacked.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyAnAttackedBotCopiesOnAnotherTurn(int seats)
    {
        using var game = Table(seats);
        var bots = game.Players.Where(p => p != game.Bob).ToList();
        var made = new Dictionary<Player, List<Copying>>();
        foreach (var bot in bots)
        {
            var mirror = Put(game, bot, Mirror);
            Put(game, bot, "Colossal Dreadmaw").Tap();
            Put(game, bot, "Island", 6);
            made[bot] = Copies(game, mirror);
        }
        var attacked = new HashSet<Player>();
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ =>
            attacked.UnionWith(game.Context().Combat!.AttackedPlayers));
        Put(game, game.Bob, "Hill Giant");

        await game.RunTurnAsync(game.Bob);

        attacked.Should().ContainSingle();
        foreach (var bot in bots)
            if (attacked.Contains(bot))
                made[bot].Should().Equal(new Copying(StepStateType.DeclareAttackers, "Colossal Dreadmaw"));
            else made[bot].Should().BeEmpty("it is not attacked");
    }

    // The simple bot pays only with mana it already has, so it is asked with that mana, and does what it says.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSimpleBotCopiesTheBiggestItMayAndNotAgainInResponse(int seats)
    {
        using var game = Table(seats);
        var mirror = Put(game, game.Alice, Mirror);
        Put(game, game.Alice, "Ghalta, Primal Hunger");
        var giant = Put(game, game.Alice, "Hill Giant");
        var bot = new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "8");
        var made = Copies(game, mirror);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();

        made.Select(m => m.Target).Should().Equal(giant.Name);
        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().Be(PriorityAction.Pass);
        (await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Alice))).Should().Be(PriorityAction.Pass);
    }

    /// <summary>Whole seeded games with the three cards in every deck: they finish, and copies are made.</summary>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 1)]
    [InlineData(4, 2)]
    public async Task ASeededGameFinishesWithCopiesMade(int seats, int seed)
    {
        var order = new Random(seed);
        TestSeat Seat()
        {
            var deck = Enumerable.Repeat("Island", 14).Concat(Enumerable.Repeat("Forest", 8))
                .Concat(new[] { Mirror, Man, Planet, "Grizzly Bears", "Coral Merfolk", "Craw Wurm", "Isamaru, Hound of Konda" }
                    .SelectMany(card => Enumerable.Repeat(card, 4))).ToArray();
            order.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, seed: seed, dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed));
        var made = new List<string>();
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (IsCopying(e.Ability)) made.Add($"{game.Context().CurrentPhase} {((ICard)e.Ability.Source).Name}");
        });

        var result = await game.PlayFromStartAsync(turns: 30 * seats).WaitAsync(HangGuard.Bound);

        output.WriteLine($"seats={seats} seed={seed} winner={result.Winner?.Name ?? "none"} "
            + string.Join("; ", made.GroupBy(m => m).Select(g => $"{g.Key} x{g.Count()}")));
        made.Should().NotBeEmpty();
    }
}
