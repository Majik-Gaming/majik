using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Shield counters beside other protections, departures, combat steps and the bots (CR 122.1c, 616.1).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ShieldCounterSituationsInAGameTests
{
    /// <summary>CR 616.1, 800.4a. The controller who is asked leaves: the creature goes back to its owner, who chooses.</summary>
    [Fact]
    public async Task TheOwnerChoosesWhenTheAskedControllerLeaves()
    {
        using var game = Open(4);
        var stolen = Shielded(game, game.Bob, "Hill Giant");
        var other = Shielded(game, game.Players[3], "Grizzly Bears");
        stolen.AddRegenerationShield();
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        Assert.Same(game.Carol, stolen.Controller);
        var asked = new List<Player>();
        game.SetAgent(game.Carol, new Chooser(asked, game.Carol, () => _ = game.Game.ConcedeWhenNextChecked(game.Carol)));
        game.SetAgent(game.Bob, new Chooser(asked, game.Bob));

        await Sweep(game);

        Assert.Equal([game.Carol, game.Bob], asked);
        Assert.Same(game.Bob, stolen.Controller);
        Assert.True(stolen.IsPresentOnBattlefield);
        Assert.Equal((0, 1), (Shields(stolen), stolen.RegenerationShieldCount));
        Assert.True(other.IsPresentOnBattlefield);
        Assert.Equal(0, Shields(other));
    }

    /// <summary>CR 800.4a. The spell's controller leaves while another player chooses: nothing is destroyed or spent.</summary>
    [Fact]
    public async Task NothingIsSpentWhenTheSpellsControllerLeavesDuringTheChoice()
    {
        using var game = Open(4);
        var first = Shielded(game, game.Bob, "Hill Giant");
        first.AddRegenerationShield();
        var second = Shielded(game, game.Carol, "Grizzly Bears");
        var bare = (Permanent)game.Place(game.Carol, "Hill Giant");
        var asked = new List<Player>();
        game.SetAgent(game.Bob, new Chooser(asked, game.Bob, () => _ = game.Game.ConcedeWhenNextChecked(game.Alice)));

        await Sweep(game);

        Assert.Equal([game.Bob], asked);
        Assert.True(game.Alice.HasLost);
        Assert.All(new[] { first, second, bare }, card => Assert.True(card.IsPresentOnBattlefield));
        Assert.Equal((1, 1, 1), (Shields(first), first.RegenerationShieldCount, Shields(second)));
    }

    /// <summary>CR 800.4a. The asked player takes their creature with them; the rest of the sweep goes on.</summary>
    [Fact]
    public async Task TheRestIsDestroyedWhenTheAskedOwnerLeaves()
    {
        using var game = Open(4);
        var first = Shielded(game, game.Bob, "Hill Giant");
        first.AddRegenerationShield();
        var second = Shielded(game, game.Carol, "Grizzly Bears");
        var bare = (Permanent)game.Place(game.Carol, "Hill Giant");
        var asked = new List<Player>();
        game.SetAgent(game.Bob, new Chooser(asked, game.Bob, () => _ = game.Game.ConcedeWhenNextChecked(game.Bob)));

        await Sweep(game);

        Assert.Equal([game.Bob], asked);
        Assert.False(first.IsPresentOnBattlefield);
        Assert.True(second.IsPresentOnBattlefield);
        Assert.Equal(0, Shields(second));
        Assert.Equal(ZoneType.Graveyard, bare.Zone);
    }

    /// <summary>CR 616.1. A bot whose creature is safe by protection keeps its shield counter.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotDoesNotSpendTheCounterBesideProtection(bool client)
    {
        using var game = Open(2);
        var knight = Shielded(game, game.Alice, "Silver Knight");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        SeatBot(game, client);

        var dealt = await Hit(game, knight, giant, 3);

        Assert.Equal(0, dealt);
        Assert.Equal(1, Shields(knight));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotSpendsTheCounterThatIsWorthLess(bool client)
    {
        using var game = Open(2);
        var phantom = Shielded(game, game.Alice, "Phantom Centaur");
        CountersService.Add(phantom, CounterType.PlusOnePlusOne, 3);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        SeatBot(game, client);

        Assert.Equal(0, await Hit(game, phantom, giant, 3));
        Assert.Equal(4, Shields(phantom) + phantom.Counters.Count(CounterType.PlusOnePlusOne) + 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task APlayerChoosesBetweenTheCounterAndProtection(int order)
    {
        using var game = Open(2);
        var knight = Shielded(game, game.Alice, "Silver Knight");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueReplacementOrder(order);

        Assert.Equal(0, await Hit(game, knight, giant, 3));

        var asked = Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
        Assert.Equal(2, asked.Count);
        Assert.Equal(asked[order].Contains("shield counter", StringComparison.Ordinal) ? 0 : 1, Shields(knight));
    }

    /// <summary>The bot counts what a shield counter keeps when it judges a sweep.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ABotSweepsOnlyWhenTheOtherSideIsNotShielded(bool client, bool mine)
    {
        using var game = Open(2);
        foreach (var name in new[] { "Rumbling Baloth", "Hill Giant" })
        {
            Put(game, game.Alice, name, mine);
            Put(game, game.Bob, name, !mine);
        }
        var disk = (Permanent)game.Place(game.Alice, "Nevinyrral's Disk");
        game.AddMana(game.Alice, "1");
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        var bot = SeatBot(game, client);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.Equal(mine, action is PriorityAction.ActivateAbility used && ReferenceEquals(used.Ability.Source, disk));
    }

    [Fact]
    public async Task TheClientBotKeepsASweeperThatWouldTakeOnlyShieldCounters()
    {
        using var game = Open(2);
        game.Place(game.Alice, "Hill Giant");
        Shielded(game, game.Bob, "Rumbling Baloth");
        game.Place(game.Alice, "Day of Judgment", ZoneType.Hand);
        game.AddMana(game.Alice, "2WW");
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);

        Assert.IsNotType<PriorityAction.CastSpell>(await SeatBot(game, client: true).ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    /// <summary>CR 510.2, 122.1c. One counter covers every blocker of a strike step.</summary>
    [Theory]
    [InlineData("Hill Giant", false)]
    [InlineData("Youthful Knight", true)]
    public void OneCounterSavesTheAttackerFromAllBlockersOfAStep(string second, bool doomed)
    {
        using var game = Open(2);
        var attacker = Shielded(game, game.Alice, "Grizzly Bears");
        Permanent[] blockers = [(Permanent)game.Place(game.Bob, "Rumbling Baloth"), (Permanent)game.Place(game.Bob, second)];
        CountersService.Add(blockers[1], CounterType.PlusOnePlusOne, 2);
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Alice, game.Bob, attacker);
        foreach (var blocker in blockers) LiveAttack.Block(blocker, attacker);
        using var scope = game.Game.EnterScope();

        Assert.Equal(doomed, SacrificeSituation.IsDoomed(attacker));
    }

    /// <summary>CR 615.12. The bot's own protections are no reason to stop prevention.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotDoesNotStopItsOwnPrevention(bool client)
    {
        using var game = Open(2);
        Shielded(game, game.Alice, "Hill Giant");
        game.Place(game.Alice, "Silver Knight");
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Flaring Pain", ZoneType.Hand);
        game.AddMana(game.Alice, "1R");
        game.SetTurn(game.Alice);
        var bot = SeatBot(game, client);
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    /// <summary>CR 122.1c, 704.5g, 701.19a. Lethal damage is no effect: only regeneration can replace that destruction, and nobody is asked.</summary>
    [Fact]
    public async Task LethalDamageRegeneratesWithoutAskingAboutTheShieldCounter()
    {
        using var game = Open(2);
        var giant = Shielded(game, game.Bob, "Hill Giant");
        CountersService.Add(giant, CounterType.Shield);
        giant.AddRegenerationShield();
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        Assert.Equal(3, DamageFunnel.Deal(giant, 3, game.Alice));

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Empty(game.Script(game.Bob).ReplacementOrdersAsked);
        Assert.True(giant.IsPresentOnBattlefield && giant.IsTapped);
        Assert.Equal((1, 0), (Shields(giant), giant.RegenerationShieldCount));
    }

    /// <summary>CR 614.5, 614.9, 615.12. The damage loses a counter of each permanent it would be dealt to on its way.</summary>
    [Theory]
    [InlineData(false, 1, 0, 1)]
    [InlineData(true, 0, 4, 1)]
    [InlineData(true, 1, 4, 0)]
    public async Task MovedDamageMeetsTheCounterOfItsNewRecipient(bool unpreventable, int order, int marked, int first)
    {
        using var game = Open(2);
        game.SetTurn(game.Alice);
        var titan = Shielded(game, game.Bob, "Sun Titan");
        var giant = Shielded(game, game.Bob, "Palisade Giant");
        game.Script(game.Bob).QueueReplacementOrder(order);
        var spell = game.Place(game.Alice, unpreventable ? "Pinpoint Avalanche" : "Flame Slash", ZoneType.Hand);
        game.AddMana(game.Alice, unpreventable ? "3RR" : "R");
        Assert.True(await game.CastAsync(game.Alice, spell, titan));

        await game.ResolveAsync();

        Assert.Equal((marked, 0), (giant.MarkedDamage, titan.MarkedDamage));
        Assert.Equal((first, 0), (Shields(titan), Shields(giant)));
    }

    /// <summary>CR 122.1c, 615.12. A counter is no reason to give up a creature that a destruction leaves alone.</summary>
    [Fact]
    public async Task AShieldedCreatureIsNotGivenUpBeforeADestruction()
    {
        using var game = Open(2);
        var target = Shielded(game, game.Alice, "Hill Giant");
        var bare = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        game.SetTurn(game.Bob);
        await Sweeper(game, game.Bob);
        using var scope = game.Game.EnterScope();
        Assert.False(SacrificeSituation.IsDoomed(target));
        Assert.True(SacrificeSituation.IsDoomed(bare));
    }

    private static void Put(TestGame game, Player player, string name, bool shielded)
    {
        if (shielded) Shielded(game, player, name);
        else game.Place(player, name);
    }

    private static async Task Sweeper(TestGame game, Player player)
    {
        var spell = game.Place(player, "Day of Judgment", ZoneType.Hand);
        game.AddMana(player, "2WW");
        Assert.True(await game.CastAsync(player, spell));
    }

    private static async Task Sweep(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        await Sweeper(game, game.Alice);
        await game.ResolveAsync();
    }

    private static async Task<int> Hit(TestGame game, Permanent target, Permanent source, int amount)
    {
        using var scope = game.Game.EnterScope();
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), null);
        return Assert.Single(await DamageFunnel.DealTogetherAsync([new(target, amount, source)], context)).Amount;
    }

    private static int Shields(Permanent card) => card.Counters.Count(CounterType.Shield);

    private static Permanent Shielded(TestGame game, Player player, string name, int count = 1)
    {
        var card = (Permanent)game.Place(player, name);
        CountersService.Add(card, CounterType.Shield, count);
        return card;
    }

    private static TestGame Open(int seats) => EnteredThisTurnInAGameTests.NewGame(seats);

    private static IPlayerAgent SeatBot(TestGame game, bool client)
    {
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 31, Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private sealed class Chooser(List<Player> asked, Player seat, Action? then = null) : StubAgent, IPlayerAgent
    {
        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) => Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders, CancellationToken ct)
        {
            asked.Add(seat);
            then?.Invoke();
            var shield = Assert.Single(orders, option => option.Contains("a shield counter is removed", StringComparison.Ordinal));
            return Task.FromResult(orders.ToList().IndexOf(shield));
        }
    }
}
