using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CounterActionGames
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void BolsterVisitsEachCreatureOnce(int count)
    {
        using var game = new TestGame();
        for (var i = 0; i < count; i++) game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Ornithopter");
        var visits = 0;

        var tied = CounterActions.BolsterCandidates(game.Alice, _ =>
        {
            visits++;
            return false;
        });

        Assert.Equal(count, visits);
        Assert.Equal(count, tied.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BolsterUsesTheCurrentMinimumForTheControllerOfTheDeathTrigger(int seats)
    {
        const string name = "Abzan Skycaptain";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var source = (Permanent)game.Place(game.Alice, name);
        var outsider = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var first = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var shrouded = (Permanent)game.Place(game.Bob, "Nimble Mongoose");
        var oldMinimum = (Permanent)game.Place(game.Bob, "Birds of Paradise");
        // Keep the old minimum below the two bears until the trigger is on the stack.
        CountersService.Add(first, CounterType.PlusOnePlusOne);
        CountersService.Add(shrouded, CounterType.PlusOnePlusOne);
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        game.Leave(source, ZoneType.Graveyard);
        CountersService.Add(oldMinimum, CounterType.PlusOnePlusOne, 2);
        ICard[] offered = [];
        game.Script(game.Bob).QueueFromBattlefield(cards =>
        {
            offered = [.. cards];
            return shrouded;
        });

        await game.ResolveAsync();

        Assert.Equal(3, shrouded.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, first.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, outsider.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, oldMinimum.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, offered.Length);
        Assert.Contains(first, offered);
        Assert.Contains(shrouded, offered);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task EndureUsesTheChosenReplacementPath(int seats, bool counters)
    {
        const string name = "Dusyut Earthcarver";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        game.Place(game.Alice, "Hardened Scales");
        game.Place(game.Alice, "Parallel Lives");
        var source = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).QueueYesNo(counters);

        await game.ResolveAsync();

        Assert.Equal(counters ? 4 : 0, source.Counters.Count(CounterType.PlusOnePlusOne));
        var spirits = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(counters ? 0 : 2, spirits.Length);
        Assert.All(spirits, spirit =>
        {
            Assert.True(spirit.HasSubtype(CardSubtype.Spirit));
            Assert.Equal(3, spirit.GetEffectivePower());
            Assert.Equal(3, spirit.GetEffectiveToughness());
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndureAfterLeavingCreatesASpiritForTheLastController(int seats)
    {
        const string name = "Anafenza, Unyielding Lineage";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var source = (Permanent)game.Place(game.Alice, name);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        game.Leave(bear, ZoneType.Graveyard);
        game.Leave(source, ZoneType.Exile);
        game.Enter(game.Alice, source);

        await game.ResolveAsync();

        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken));
        var spirit = Assert.Single(game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken));
        Assert.True(spirit.HasSubtype(CardSubtype.Spirit));
        Assert.Equal(2, spirit.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndureZeroHasNoPromptOrBoardChange(int seats)
    {
        const string name = "Warden of the Grove";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        game.Place(game.Alice, name);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).OtherOptionalAnswer = () =>
            throw new InvalidOperationException("Endure 0 must not offer a choice.");

        await game.ResolveAsync();

        Assert.Equal(0, entrant.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndureCreatesTheSpiritWhenCountersAreProhibited(int seats)
    {
        const string name = "Dusyut Earthcarver";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        game.Place(game.Bob, "Solemnity");
        var source = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).OtherOptionalAnswer = () =>
            throw new InvalidOperationException("Solemnity rules out the counter choice.");

        await game.ResolveAsync();

        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
        Assert.True(token.HasSubtype(CardSubtype.Spirit));
        Assert.Equal(3, token.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PayingBlightStillCreatesItsTokensWhenTheCounteredCreatureDies(int seats)
    {
        const string name = "Boggart Mischief";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var creature = game.Place(game.Alice, "Llanowar Elves");
        var outsider = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        game.Script(game.Alice).QueueYesNo(true);
        game.Enter(game.Alice, name);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(0, outsider.Counters.Count(CounterType.MinusOneMinusOne));
        var goblins = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, goblins.Length);
        Assert.All(goblins, card => Assert.True(card.HasSubtype(CardSubtype.Goblin)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BlightCostRemainsPaidWhenAReplacementReducesItToZero(int seats)
    {
        const string name = "Boggart Mischief";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var vizier = (Permanent)game.Place(game.Alice, "Vizier of Remedies");
        game.Script(game.Alice).QueueYesNo(true);
        game.Enter(game.Alice, name);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, vizier.Zone);
        Assert.Equal(0, vizier.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(2, game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(card => card.IsToken && card.HasSubtype(CardSubtype.Goblin)));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task OptionalBlightOnlyOffersPaymentWithAnEligibleCreature(int seats, bool hasCreature, bool prohibited)
    {
        const string name = "Boggart Mischief";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var outside = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var own = hasCreature ? (Permanent)game.Place(game.Alice, "Grizzly Bears") : null;
        if (prohibited) game.Place(game.Bob, "Solemnity");
        var offers = 0;
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ =>
        {
            offers++;
            return false;
        };
        game.Enter(game.Alice, name);

        await game.ResolveAsync();

        Assert.Equal(hasCreature && !prohibited ? 1 : 0, offers);
        Assert.Equal(0, outside.Counters.Count(CounterType.MinusOneMinusOne));
        if (own is not null) Assert.Equal(0, own.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachOpponentChoosesBeforeAnyBlightCountersArePlaced(int seats)
    {
        const string name = "High Perfect Morcant";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        game.SetTurn(game.Bob);
        var yourCreature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponents = game.Players.Where(player => player != game.Alice).ToArray();
        var picked = new List<Permanent>();
        var asked = new List<Core.Players.Player>();
        foreach (var opponent in opponents)
        {
            var creature = (Permanent)game.Place(opponent, "Grizzly Bears");
            game.Place(opponent, "Hill Giant");
            picked.Add(creature);
            game.Script(opponent).QueueFromBattlefield(options =>
            {
                Assert.Contains(creature, options);
                Assert.All(picked, choice => Assert.Equal(0, choice.Counters.Count(CounterType.MinusOneMinusOne)));
                asked.Add(opponent);
                return creature;
            });
        }
        var placementBoards = new List<int>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(evt =>
        {
            if (evt.CounterType == CounterType.MinusOneMinusOne)
                placementBoards.Add(picked.Sum(creature => creature.Counters.Count(CounterType.MinusOneMinusOne)));
        });
        game.Enter(game.Alice, name);

        await game.ResolveAsync();

        Assert.Equal(opponents, asked);
        Assert.All(picked, creature => Assert.Equal(1, creature.Counters.Count(CounterType.MinusOneMinusOne)));
        Assert.Equal(0, yourCreature.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(Enumerable.Repeat(opponents.Length, opponents.Length), placementBoards);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    public Task SupportUsesTheXChosenForTheSpellAndIncludesOpposingCreatures(int seats, int x) =>
        PlaySupportThenTrample("The Crowd Goes Wild", seats, x);

    internal static async Task PlaySupportThenTrample(string name, int seats, int x)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Hill Giant");
        var unchanged = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "GGG");
        game.Script(game.Alice).QueueX(x);

        if (x > 0) game.Script(game.Alice).QueueTargets([own, other]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        Assert.Equal(x == 0 ? 0 : 1, own.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(x == 0 ? 0 : 1, other.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, unchanged.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(x > 0, own.HasEffectiveKeyword("Trample"));
        Assert.Equal(x > 0, other.HasEffectiveKeyword("Trample"));
        Assert.False(unchanged.HasEffectiveKeyword("Trample"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsPayForGoblinsWithTheCreatureThatCanLoseACounter(int seats, bool clientBot)
    {
        const string name = "Boggart Mischief";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var expensive = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var cheap = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(cheap, CounterType.PlusOnePlusOne);
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Equal(0, cheap.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, expensive.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(2, game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(CardSubtype.Goblin)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SupportAndBorrowUseSeparateTargetSlotsInPrintedOrder(int seats)
    {
        const string name = "Press into Service";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var yours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var borrowed = (Permanent)game.Place(game.Bob, "Hill Giant");
        var ignored = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        borrowed.Tap();
        var countersPlacedBeforeBorrowing = false;
        game.Services.EventBus.Subscribe<CounterAddedEvent>(placed =>
        {
            if (placed.Target == borrowed && placed.CounterType == CounterType.PlusOnePlusOne
                && borrowed.Controller == game.Bob)
                countersPlacedBeforeBorrowing = true;
        });
        game.AddMana(game.Alice, "4R");
        game.Script(game.Alice).QueueTargets([yours, borrowed]);
        game.Script(game.Alice).QueueTargets([borrowed]);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        Assert.True(countersPlacedBeforeBorrowing);
        Assert.Equal(1, yours.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, borrowed.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, ignored.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Same(game.Alice, borrowed.Controller);
        Assert.False(borrowed.IsTapped);
        Assert.True(borrowed.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ActivatedBlightIsPaidBeforeDamageAndCanKillTheChosenCreature(int seats)
    {
        const string name = "Sting-Slinger";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = PrintedGame(name);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var victim = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var outside = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        var opponents = game.Players.Where(player => player != game.Alice).ToArray();
        var life = opponents.Select(player => player.LifeTotal).ToArray();
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            Assert.Contains(victim, candidates);
            Assert.DoesNotContain(outside, candidates);
            return [victim];
        });

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(source.IsTapped);
        Assert.Equal(life, opponents.Select(player => player.LifeTotal));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(0, outside.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(life.Select(total => total - 2), opponents.Select(player => player.LifeTotal));
    }

    private static TestGame PrintedGame(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var definition = DefinitionGenerator.Generate(row).Card?.Definition
            ?? (name == "Boggart Mischief" ? CardDefinition.Enchantment(name, row.ManaCost!).Build()
                : CardDefinition.Creature(name, row.ManaCost!, 2, 2).Build());
        return new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = definition });
    }
}
