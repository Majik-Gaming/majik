using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Bolster, endure, blight and support (CR 701.39, 701.63, 701.68, 701.41) where another card or a departure interferes.</summary>
[OwnCardRows("another card, a departure or a bot's seat meets a bolster, an endure, a blight or a support")]
public sealed class CounterActionEdgeGames
{
    private static int Plus(ICard card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);
    private static int Minus(ICard card) => ((Permanent)card).Counters.Count(CounterType.MinusOneMinusOne);
    private static Permanent[] Tokens(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task ABlightPriceAsksItsPayerForTheOrderOfTwoReplacements(int first, int second)
    {
        // CR 616.1: one less and twice as many, in the order the payer picks.
        using var game = new TestGame();
        var payer = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        game.Place(game.Alice, "Vizier of Remedies");
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueYesNo(true);
        script.QueueChoice(_ => [payer]);
        script.QueueReplacementOrder(first);
        var blights = game.Record<KeywordActionEvent>();
        var added = game.Record<CounterAddedEvent>();

        await game.EnterAsync(game.Alice, "Blighted Blackthorn");
        await game.ResolveAsync();

        var orders = Assert.Single(script.ReplacementOrdersAsked);
        Assert.Equal(2, orders.Count);
        var vizierFirst = orders[first].IndexOf("Vizier", StringComparison.Ordinal) is >= 0 and var at
            && (orders[first].IndexOf("Vorinclex", StringComparison.Ordinal) is var other && (other < 0 || at < other));
        Assert.Equal(vizierFirst ? 2 : 3, Minus(payer));
        Assert.NotEqual(first, second);
        Assert.Single(blights, action => action.Action == "blight");
        Assert.Single(added);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.Equal(19, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatChangedSidesEnduresForItsPresentController(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Enter(game.Alice, "Dusyut Earthcarver");
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => throw new InvalidOperationException("Not Alice's creature.");
        game.Script(game.Bob).QueueYesNo(false);

        await game.ResolveAsync();

        Assert.Equal(0, Plus(source));
        Assert.Empty(Tokens(game.Alice));
        Assert.Equal(3, Assert.Single(Tokens(game.Bob)).GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWardenThatLeftStillCountsEveryKindOfCounter(int seats)
    {
        // CR 608.2h: the counters it last had, of every kind. The creature that entered endures.
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var warden = (Permanent)game.Place(game.Alice, "Warden of the Grove");
        CountersService.Add(warden, CounterType.PlusOnePlusOne, 2);
        CountersService.Add(warden, CounterType.Charge);
        var bear = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        game.Leave(warden, ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        Assert.Equal(3, Plus(bear));
        Assert.Empty(Tokens(game.Alice));
        Assert.Contains(game.Script(game.Alice).YesNoAsked, question => question.Contains("Grizzly Bears", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Exile)]
    public async Task ACreatureThatLeftAndCameBackLeavesASpirit(ZoneType through)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Enter(game.Alice, "Fortress Kin-Guard");
        game.Leave(source, through);
        game.Enter(game.Alice, source);
        game.Script(game.Alice).QueueYesNo(true);

        // The second entry's own trigger gives counters. The first one's object is gone.
        await game.ResolveAsync();

        Assert.Equal(1, Plus(source));
        Assert.Equal(1, Assert.Single(Tokens(game.Alice)).GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStingSlingerThatDiesOfItsOwnPriceStillDealsItsDamage(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Sting-Slinger");
        source.ClearSummoningSickness();
        CountersService.Add(source, CounterType.MinusOneMinusOne, 2);
        game.AddMana(game.Alice, "1R");
        var blights = game.Record<KeywordActionEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.All(game.Players.Where(player => player != game.Alice), player => Assert.Equal(18, player.LifeTotal));
        Assert.Single(blights, action => action.Action == "blight");
    }

    [Fact]
    public async Task AStingSlingerWithoutManaPutsNoCounter()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Sting-Slinger");
        source.ClearSummoningSickness();

        Assert.False(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));

        Assert.Equal(0, Minus(source));
        Assert.False(source.IsTapped);
    }

    [Theory]
    [InlineData(false, false, 17)]
    [InlineData(true, false, 17)]
    [InlineData(true, true, 20)]
    public async Task GutsplitterGangTakesLifeFromAPayerWhoCannotOrWillNot(bool present, bool pays, int life)
    {
        using var game = new TestGame();
        var gang = (Permanent)game.Place(game.Alice, "Gutsplitter Gang");
        game.SetTurn(game.Alice, StepStateType.Draw);
        if (!present)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Leave(gang, ZoneType.Graveyard);
                return PriorityAction.Pass;
            });
        var questions = new List<string>();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = question =>
        {
            questions.Add(question);
            return pays;
        };

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Equal(pays ? 2 : 0, Minus(gang));
        await game.BeginStepAsync(StepStateType.PostCombatMain);
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Equal(present ? ["Gutsplitter Gang: put 2 -1/-1 counters on a creature you control or lose 3 life?"] : [], questions);
    }

    [Theory]
    [InlineData("Blighted Blackthorn", "Blighted Blackthorn: put 2 -1/-1 counters on a creature you control? If you do, you draw a card and lose 1 life.")]
    [InlineData("Dream Seizer", "Dream Seizer: put a -1/-1 counter on a creature you control? If you do, each opponent discards a card.")]
    [InlineData("Sourbread Auntie", "Sourbread Auntie: put 2 -1/-1 counters on a creature you control? If you do, create two 1/1 black and red Goblin creature tokens.")]
    public async Task TheOfferSaysWhatIsPaidAndWhatItBuys(string name, string expected)
    {
        using var game = new TestGame();
        var questions = new List<string>();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = question =>
        {
            questions.Add(question);
            return false;
        };
        var source = await game.EnterAsync(game.Alice, name);

        await game.ResolveAsync();

        Assert.Equal(expected, Assert.Single(questions));
        Assert.Equal(0, Minus(source));
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Empty(Tokens(game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnOpponentWithOneCreatureIsNotAsked(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var opponents = game.Players.Where(player => player != game.Alice).ToArray();
        var only = opponents.Select(opponent => (Permanent)game.Place(opponent, "Grizzly Bears")).ToArray();
        foreach (var opponent in opponents)
            game.Script(opponent).QueueFromBattlefield(_ => throw new InvalidOperationException("One creature is no choice."));

        await game.EnterAsync(game.Alice, "High Perfect Morcant");
        await game.ResolveAsync();

        Assert.All(only, creature => Assert.Equal(1, Minus(creature)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoElvesThatEnterTogetherMakeEachOpponentBlightTwice(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var giants = game.Players.Where(player => player != game.Alice)
            .Select(player => (Permanent)game.Place(player, "Hill Giant")).ToArray();
        game.Place(game.Alice, "High Perfect Morcant");
        var first = (Card)game.Game.CreateCard(game.Alice, "Llanowar Elves");
        var second = (Card)game.Game.CreateCard(game.Alice, "Elvish Mystic");
        game.Enter(game.Alice, first);
        game.Enter(game.Alice, second);
        game.Enter(game.Bob, "Fyndhorn Elves");

        await game.ResolveAsync();

        Assert.All(giants, giant => Assert.Equal(2, Minus(giant)));
        Assert.Equal(ZoneType.Battlefield, first.Zone);
    }

    [Fact]
    public async Task MorcantTapsElvesThatJustArrivedButOnlyAsASorcery()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var morcant = (Permanent)game.Place(game.Alice, "High Perfect Morcant");
        var elves = new[] { "Llanowar Elves", "Elvish Mystic" }.Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        CountersService.Add(morcant, CounterType.PlusOnePlusOne);
        var ability = Assert.Single(morcant.Abilities.OfType<IActivatedAbility>());
        game.Script(game.Alice).QueueChoice(options => options);

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        Assert.False(await game.ActivateAsync(game.Alice, ability));
        Assert.False(morcant.IsTapped);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(morcant.IsTapped);
        Assert.All(elves, elf => Assert.True(elf.IsTapped));
    }

    [Theory]
    [InlineData("Pinion Feast", 2)]
    public async Task BolsterLooksAtTheBoardAfterTheEarlierStep(string name, int count)
    {
        // The flyer destroyed first was the weakest creature. CR 608.2c.
        using var game = new TestGame();
        var flyer = game.Place(game.Alice, "Birds of Paradise");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "GGGGG");

        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, name, ZoneType.Hand), flyer));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, flyer.Zone);
        Assert.Equal(count, Plus(bear));
        Assert.Equal(0, Plus(giant));
    }

    [Fact]
    public async Task EnduringVictoryBolstersAfterYourOwnAttackerDied()
    {
        // CR 608.2c: the weakest creature is judged after the first instruction.
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        LiveAttack.Declare(game.Alice, game.Bob, attacker);
        game.AddMana(game.Alice, "WWWWW");

        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Enduring Victory", ZoneType.Hand), attacker));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(1, Plus(giant));
    }

    [Theory]
    [InlineData("Honor's Reward", "WWW", 24, 2, 0)]
    [InlineData("Map the Wastes", "GGG", 20, 1, 1)]
    public async Task TheOtherHalfOfABolsterSpellHappensWithAndWithoutACreature(
        string name, string mana, int life, int counters, int lands)
    {
        foreach (var present in new[] { true, false })
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            var bear = present ? (Permanent)game.Place(game.Alice, "Grizzly Bears") : null;
            var forest = (Permanent)game.Place(game.Alice, "Forest", ZoneType.Library);
            game.AddMana(game.Alice, mana);

            Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, name, ZoneType.Hand)));
            await game.ResolveAsync();

            Assert.Equal(life, game.Alice.LifeTotal);
            Assert.Equal(lands == 1, forest.IsPresentOnBattlefield && forest.IsTapped);
            if (bear is not null) Assert.Equal(counters, Plus(bear));
        }
    }

    [Fact]
    public async Task PinionFeastDoesNothingWithoutItsTarget()
    {
        using var game = new TestGame();
        var flyer = game.Place(game.Bob, "Birds of Paradise");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "GGGGG");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Pinion Feast", ZoneType.Hand), flyer));
        game.Leave(flyer, ZoneType.Graveyard);

        await game.ResolveAsync();

        Assert.Equal(0, Plus(bear));
    }

    [Fact]
    public async Task SunbringersTouchCountsTheHandWithoutItselfAndGivesOnlyYoursTrample()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        CountersService.Add(giant, CounterType.PlusOnePlusOne);
        CountersService.Add(theirs, CounterType.PlusOnePlusOne);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, "GGGG");

        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Sunbringer's Touch", ZoneType.Hand)));
        await game.ResolveAsync();

        Assert.Equal(3, Plus(bear));
        Assert.True(bear.HasEffectiveKeyword("Trample"));
        Assert.True(giant.HasEffectiveKeyword("Trample"));
        Assert.False(theirs.HasEffectiveKeyword("Trample"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task DragonscaleGeneralCountsTappedCreaturesOfItsController(int tapped)
    {
        using var game = new TestGame();
        var general = (Permanent)game.Place(game.Alice, "Dragonscale General");
        var mine = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        using (game.Game.EnterScope())
        {
            foreach (var creature in mine.Take(tapped)) creature.Tap();
            theirs.Tap();
            land.Tap();
        }
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);

        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(tapped, mine.Sum(Plus));
        Assert.Equal(0, Plus(general));
        Assert.Equal(0, Plus(theirs));
    }

    [Fact]
    public async Task SupportSkipsATargetThatLeftAndGivesTrampleToTheirCreatureWithACounter()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var gone = (Permanent)game.Place(game.Alice, "Hill Giant");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var countered = (Permanent)game.Place(game.Bob, "Hill Giant");
        CountersService.Add(countered, CounterType.PlusOnePlusOne);
        game.AddMana(game.Alice, "GGG");
        var script = game.Script(game.Alice);
        script.QueueX(2);
        script.QueueTargets([gone, theirs]);
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(game.Place(game.Alice, "The Crowd Goes Wild", ZoneType.Hand), [])));
        game.Leave(gone, ZoneType.Hand);

        await game.ResolveAsync();

        Assert.Equal(1, Plus(theirs));
        Assert.True(theirs.HasEffectiveKeyword("Trample"));
        Assert.True(countered.HasEffectiveKeyword("Trample"));
        Assert.Equal(1, Plus(countered));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SinisterGnarlbarkDrawsWithOrWithoutACreature(bool present)
    {
        using var game = new TestGame();
        var gnarlbark = (Permanent)game.Place(game.Alice, "Sinister Gnarlbark");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Swamp", ZoneType.Library);
        if (!present)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
            {
                game.Leave(gnarlbark, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);

        await game.BeginStepAsync(StepStateType.End);

        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.Equal(present ? 1 : 0, Minus(gnarlbark));
        Assert.Equal(0, Minus(bear));
    }

    [Theory]
    [InlineData("Grizzly Bears", false)]
    [InlineData("Raging Goblin", true)]
    public async Task BoggartMischiefDrainsOnlyForAGoblinYouControl(string name, bool drains)
    {
        using var game = new TestGame();
        var mischief = game.Place(game.Alice, "Boggart Mischief");
        var creature = game.Place(game.Alice, name);
        game.Leave(game.Place(game.Bob, "Raging Goblin"), ZoneType.Graveyard);
        game.Leave(creature, ZoneType.Graveyard);
        game.Leave(mischief, ZoneType.Graveyard);

        await game.ResolveAsync();

        Assert.Equal(drains ? 21 : 20, game.Alice.LifeTotal);
        Assert.Equal(drains ? 19 : 20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task AnafenzaSeesOnlyAnotherNontokenCreatureOfYours()
    {
        using var game = new TestGame();
        var spirit = (Permanent)await game.EnterAsync(game.Alice, "Anafenza, Kin-Tree Spirit");
        await game.ResolveAsync();
        Assert.Equal(0, Plus(spirit));
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(0, Plus(spirit));
        await game.EnterAsync(game.Alice, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal(1, Plus(spirit));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task AnOfferWithTargetsIsAskedWhetherOrNotAnyWasChosen(int chosen)
    {
        using var game = new TestGame();
        var numot = (Permanent)game.Place(game.Alice, "Numot, the Devastator");
        numot.ClearSummoningSickness();
        var lands = Enumerable.Range(0, 2).Select(_ => game.Place(game.Bob, "Forest")).ToArray();
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(numot, game.Bob)]));
        script.QueueTargets(lands.Take(chosen).Cast<object>().ToArray());
        var asked = 0;
        script.OtherDeclarativeYesNoAnswer = _ => ++asked > 0;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, asked);
        Assert.Equal(14, game.Bob.LifeTotal);
        Assert.Equal(chosen, lands.Count(land => land.Zone == ZoneType.Graveyard));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DescendantOfStormsPaysThenEndures(bool counters)
    {
        using var game = new TestGame();
        var human = (Permanent)game.Place(game.Alice, "Descendant of Storms");
        human.ClearSummoningSickness();
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(human, game.Bob)]));
        var questions = new List<string>();
        script.OtherDeclarativeYesNoAnswer = question =>
        {
            questions.Add(question);
            return questions.Count == 1 || counters;
        };
        script.OtherOptionalAnswer = () => counters;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal("Descendant of Storms: pay {1}{W} to endure 1 (a +1/+1 counter on it or a 1/1 white Spirit)?", questions[0]);
        Assert.Equal("Put 1 +1/+1 counter on Descendant of Storms? Choose No to create a 1/1 white Spirit.",
            Assert.Single(questions.Skip(1).Concat(script.YesNoAsked)));
        Assert.Equal(counters ? 1 : 0, Plus(human));
        Assert.Equal(counters ? 0 : 1, Tokens(game.Alice).Length);
        Assert.Equal(counters ? 17 : 18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ALeavingOpponentNeitherBlightsNorHoldsUpTheOthers(int leaver)
    {
        // CR 800.4a, 101.4. The one who leaves while choosing places nothing. The others still do.
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var creatures = game.Players.Select(player => (Permanent)game.Place(player, "Hill Giant")).ToArray();
        foreach (var player in game.Players) game.Place(player, "Rumbling Baloth");
        for (var i = 1; i < 4; i++)
        {
            var seat = i;
            game.Script(game.Players[seat]).QueueFromBattlefield(_ =>
            {
                if (seat == leaver) game.Game.ConcedeWhenNextChecked(game.Players[seat]);
                return creatures[seat];
            });
        }

        await game.EnterAsync(game.Alice, "High Perfect Morcant");
        await game.ResolveAsync();

        for (var i = 1; i < 4; i++)
            if (i != leaver) Assert.Equal(1, Minus(creatures[i]));
        Assert.Equal(0, Minus(creatures[0]));
        Assert.Equal(3, game.Game.Players.Count(player => player.IsInGame));
    }

    [Fact]
    public async Task TheAnafenzaThatSurvivesTheLegendRuleEndures()
    {
        // Two copies: only the survivor sees another creature die.
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Anafenza, Unyielding Lineage");
        var theirs = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).OtherOptionalAnswer = () => true;
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => true;
        game.Leave(theirs, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(0, Plus(first));

        await game.EnterAsync(game.Alice, "Anafenza, Unyielding Lineage");
        await game.ResolveAsync();

        var left = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.Name.StartsWith("Anafenza", StringComparison.Ordinal));
        // CR 603.10a: the survivor saw the other die, and the dead one saw only itself.
        Assert.Equal(2, Plus(left));
        Assert.Empty(Tokens(game.Alice));
    }

    [Theory]
    [InlineData("Cached Defenses", false)]
    [InlineData("Cached Defenses", true)]
    [InlineData("Dromoka's Gift", false)]
    [InlineData("Dromoka's Gift", true)]
    [InlineData("Sunbringer's Touch", false)]
    [InlineData("Sunbringer's Touch", true)]
    [InlineData("The Crowd Goes Wild", false)]
    [InlineData("The Crowd Goes Wild", true)]
    public async Task ABotHoldsACounterSpellUntilItHasACreature(string name, bool client)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, client));
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Bob, "Hill Giant");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 3; i++)
        {
            game.Place(game.Alice, "Mountain", ZoneType.Library);
            game.Place(game.Bob, "Mountain", ZoneType.Library);
        }

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Hand, spell.Zone);

        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bear.ClearSummoningSickness();
        await game.RunTurnAsync(game.Alice, turn: 4);
        await game.RunTurnAsync(game.Alice, turn: 6);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.True(Plus(bear) > 0);
    }

    [Theory]
    [InlineData(false, 3, 3, false)]
    [InlineData(true, 3, 3, false)]
    [InlineData(false, 20, 17, true)]
    [InlineData(true, 20, 17, true)]
    public async Task ABotSavesItsLifeWithGutsplitterGangButKeepsItWholeWhenHealthy(bool client, int before, int after, bool whole)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, Bot(game, client));
        var gang = (Permanent)game.Place(game.Alice, "Gutsplitter Gang");
        CountersService.Add(gang, CounterType.MinusOneMinusOne, 4);
        game.Alice.LoseLife(20 - before);
        game.SetTurn(game.Alice, StepStateType.Draw);

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Equal(after, game.Alice.LifeTotal);
        Assert.Equal(whole ? ZoneType.Battlefield : ZoneType.Graveyard, gang.Zone);
    }

    private static IPlayerAgent Bot(TestGame game, bool client) =>
        client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
}
