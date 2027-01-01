using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class DamagePreventionBotTests(ITestOutputHelper output)
{
    public static TheoryData<bool, int, bool> Tables
    {
        get
        {
            var rows = new TheoryData<bool, int, bool>();
            foreach (var client in new[] { false, true })
                foreach (var seats in new[] { 2, 4 })
                    foreach (var lands in new[] { false, true })
                        rows.Add(client, seats, lands);
            return rows;
        }
    }

    public static TheoryData<bool, int, bool, string> DividedShields
    {
        get
        {
            var rows = new TheoryData<bool, int, bool, string>();
            foreach (var args in Tables)
                foreach (var name in new[] { "Remedy", "Embolden", "Pollen Remedy" })
                    rows.Add((bool)args[0]!, (int)args[1]!, (bool)args[2]!, name);
            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(DividedShields))]
    public async Task AWaitingDivisionCoversOnlyDamageBelowIt(bool client, int seats, bool lands, string name)
    {
        using var game = Table(seats);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, name, ZoneType.Hand);
        Mana(game, game.Alice, lands, "4WW", "Plains", "Plains", "Plains", "Plains", "Plains", "Plains");
        await Threat(game, game.Bob, "Shock", "R", bear);

        var bot = Bot(game.Alice, client);
        game.SetAgent(game.Alice, bot);
        var first = Assert.IsType<PriorityAction.CastSpell>(await Decide(game, game.Alice, bot));
        Assert.True(await game.ActAsync(game.Alice, first));
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, game.Alice, bot));

        await Threat(game, game.Bob, "Shock", "R", bear);
        var response = await Decide(game, game.Alice, bot);
        Assert.True(response is PriorityAction.CastSpell,
            $"Expected a response above the shield with {game.Alice.ManaPool.Total} mana floating and "
            + $"{game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.Name == "Plains" && !p.IsTapped)} untapped Plains.");
        Assert.Equal(name, ((PriorityAction.CastSpell)response).Card.Name);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task RadianceCountsEveryOpposingSave(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Bob;
        game.Place(you, "Wojek Apothecary");
        var bear = game.Place(you, "Grizzly Bears");
        var opponents = game.Players.Where(p => p != you).ToArray();
        for (var i = 0; i < 3; i++)
            game.Place(opponents[i % opponents.Length], "Grizzly Bears");
        Mana(game, you, lands, "W", "Plains");
        await Threat(game, game.Alice, "Pyroclasm", "1R");

        var bot = Bot(you, client);
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, bot));

        // CR 105.2c: Ornithopter has no color to share. Its independent save is worthwhile.
        var colorless = game.Place(you, "Ornithopter");
        game.SetAgent(you, bot);
        var activate = Assert.IsType<PriorityAction.ActivateAbility>(await Decide(game, you, bot));
        Assert.True(await game.ActAsync(you, activate));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(ZoneType.Battlefield, colorless.Zone);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task PanaceaPaysTwiceTheSmallestXThatSaves(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Bob;
        var panacea = (Permanent)game.Place(you, "Panacea");
        var bear = game.Place(you, "Grizzly Bears");
        Mana(game, you, lands, "5", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes");
        await Threat(game, game.Alice, "Pyroclasm", "1R");

        var bot = Bot(you, client);
        game.SetAgent(you, bot);
        var activate = Assert.IsType<PriorityAction.ActivateAbility>(await Decide(game, you, bot));
        Assert.Same(panacea, activate.Ability.Source);
        Assert.True(await game.ActAsync(you, activate));
        Assert.Equal(3, lands ? you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(p => p != panacea && !p.IsTapped && p.Name == "Wastes") : you.ManaPool.Total);
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task AlabasterPotionChoosesPreventionAndJustEnoughX(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var bear = game.Place(you, "Grizzly Bears");
        var potion = game.Place(you, "Alabaster Potion", ZoneType.Hand);
        Mana(game, you, lands, "2WW", "Plains", "Plains", "Wastes", "Wastes");
        await Threat(game, game.Bob, "Shock", "R", bear);

        var bot = Bot(you, client);
        game.SetAgent(you, bot);
        var casts = game.Record<SpellCastEvent>();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Decide(game, you, bot));
        Assert.Same(potion, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        var spell = Assert.IsType<StackSpell>(Assert.Single(casts).Spell);
        Assert.Equal(1, spell.ChosenX);
        Assert.Same(bear, Assert.Single(spell.ChosenTargets));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task AlabasterPotionPaysTheNextLegalXUnderVoidWinnower(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.Place(game.Bob, "Void Winnower");
        var bear = game.Place(you, "Grizzly Bears");
        game.Place(you, "Alabaster Potion", ZoneType.Hand);
        Mana(game, you, lands, "5WW", "Plains", "Plains", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes");
        await Threat(game, game.Bob, "Lightning Bolt", "R", bear);

        var bot = Bot(you, client);
        game.SetAgent(you, bot);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Decide(game, you, bot));
        Assert.True(await game.ActAsync(you, cast));
        var spell = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Same(bear, Assert.Single(spell.ChosenTargets));
        // Two points save the Bears, but X = 2 gives the spell an even mana value (CR 202.3e, 601.2e).
        Assert.Equal(3, spell.ChosenX);
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task StreamOfLifeWaitsForMoreThanOneLifeUnlessLow(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you, turn: 2);
        game.Place(you, "Stream of Life", ZoneType.Hand);
        Mana(game, you, lands, "1G", "Forest", "Forest");
        var bot = Bot(you, client);
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, bot));

        you.LifeTotal = 2;
        Assert.IsType<PriorityAction.CastSpell>(await Decide(game, you, bot));
        game.Place(game.Bob, "Sulfuric Vortex");
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, Bot(you, client)));
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task StreamOfLifeSpendsEveryPayableXOnItself(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        you.LifeTotal = 7;
        game.Bob.LifeTotal = 2;
        var stream = game.Place(you, "Stream of Life", ZoneType.Hand);
        Mana(game, you, lands, "4G", "Forest", "Wastes", "Wastes", "Wastes", "Wastes");

        var bot = Bot(you, client);
        game.SetAgent(you, bot);
        var casts = game.Record<SpellCastEvent>();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Decide(game, you, bot));
        Assert.Same(stream, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        Assert.Equal(4, Assert.Single(casts).Spell.ChosenX);
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(11, you.LifeTotal);
        Assert.Equal(2, game.Bob.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task AWaitingShareFollowsItsPositionAndDisappearsWhenIllegal(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var first = game.Place(you, "Hill Giant");
        var second = game.Place(you, "Hill Giant");
        var redirected = game.Place(you, "Grizzly Bears");
        game.Place(you, "Remedy", ZoneType.Hand);
        Mana(game, you, lands, "1W", "Plains", "Wastes");
        await Threat(game, you, "Pyroclasm", "1R");
        var casts = game.Record<SpellCastEvent>();
        game.Script(foe).QueueTargets([first, second]);
        game.Script(foe).QueueDamageDivision(1, 4);
        await Threat(game, foe, "Remedy", "1W");
        var waiting = Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(casts).Spell);
        Assert.True(waiting.TryRedirectTarget(0, redirected, game.Context(foe)));
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, Bot(you, client)));

        // CR 608.2b: the opponent's redirected share now fails hexproof. The bot's own Remedy can still aim there.
        game.Place(you, "Asceticism");
        Assert.IsType<PriorityAction.CastSpell>(await Decide(game, you, Bot(you, client)));
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task RadianceAimsAtTheBetterLegalColorGroup(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Bob;
        var apothecary = (Permanent)game.Place(you, "Wojek Apothecary");
        var multicolor = game.Place(you, "Dryad Militant");
        var green = game.Place(you, "Elvish Lookout");
        var otherGreen = game.Place(you, "Elvish Lookout");
        var colorless = game.Place(you, "Memnite");
        var foe = game.Place(game.Alice, "Llanowar Elves");
        Mana(game, you, lands, "W", "Plains");
        await Threat(game, game.Alice, "Pyroclasm", "1R");
        // Each creature now needs one point of prevention. Elvish Lookout has shroud (CR 702.18a).
        game.Place(you, "Glorious Anthem");
        game.Place(game.Alice, "Glorious Anthem");

        var bot = Bot(you, client);
        game.SetAgent(you, bot);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await Decide(game, you, bot));
        Assert.Same(apothecary, action.Ability.Source);
        Assert.True(await game.ActAsync(you, action));
        var activation = Assert.IsAssignableFrom<ActivatedAbility>(game.Services.Stack.Top);
        Assert.Same(multicolor, Assert.Single(Assert.Single(activation.ChosenTargets)));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, multicolor.Zone);
        Assert.Equal(ZoneType.Battlefield, green.Zone);
        Assert.Equal(ZoneType.Battlefield, otherGreen.Zone);
        Assert.Equal(ZoneType.Battlefield, apothecary.Zone);
        Assert.Equal(ZoneType.Graveyard, colorless.Zone);
        Assert.Equal(ZoneType.Battlefield, foe.Zone);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task PanaceaPassesWithoutDamageOrWhenOnlyOneOfTheTwoXPaymentsFits(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Bob;
        var panacea = (Permanent)game.Place(you, "Panacea");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        game.SetTurn(you, turn: 2);
        await Threat(game, you, "Ensoul Artifact", "1U", panacea);
        await game.ResolveAsync();
        game.Place(you, "Cryptolith Rite");
        panacea.ClearSummoningSickness();
        bear.Tap();
        Assert.Contains(panacea.EffectiveAbilities, ability => ability is IManaAbility);
        game.SetTurn(game.Alice, turn: 3);
        Mana(game, you, lands, "1", "Wastes");
        var bot = Bot(you, client);
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, bot));
        await Threat(game, game.Alice, "Pyroclasm", "1R");
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, bot));
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task AlabasterPotionHoldsAtZeroAndGainsLifeWhenItCannotSaveTheCreature(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        you.LifeTotal = 7;
        var bear = game.Place(you, "Grizzly Bears");
        game.Place(you, "Alabaster Potion", ZoneType.Hand);
        Mana(game, you, lands, "WW", "Plains", "Plains");
        await Threat(game, game.Bob, "Lightning Bolt", "R", bear);
        var bot = Bot(you, client);
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, you, bot));

        Mana(game, you, lands, "1", "Wastes");
        game.SetAgent(you, bot);
        var action = Assert.IsType<PriorityAction.CastSpell>(await Decide(game, you, bot));
        Assert.True(await game.ActAsync(you, action));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Equal(8, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task StreamOfLifeHoldsAtZeroX(bool client, int seats, bool lands)
    {
        using var game = Table(seats);
        game.Alice.LifeTotal = 7;
        game.Place(game.Alice, "Stream of Life", ZoneType.Hand);
        Mana(game, game.Alice, lands, "G", "Forest");
        Assert.IsType<PriorityAction.PassAction>(await Decide(game, game.Alice, Bot(game.Alice, client)));
    }

    [Fact]
    public async Task UnrelatedWaitingShieldsDoNotRecheckEveryCandidate()
    {
        using var game = Table(2);
        var you = game.Alice;
        game.Place(you, "Remedy", ZoneType.Hand);
        game.AddMana(you, "1W");
        var bear = game.Place(you, "Grizzly Bears");
        for (var i = 0; i < 19; i++) game.Place(you, "Hill Giant");
        await Threat(game, game.Bob, "Shock", "R", bear);
        for (var i = 0; i < 9; i++)
        {
            var other = game.Place(game.Bob, "Grizzly Bears");
            if (i % 2 == 0)
                await Threat(game, game.Bob, "Mending Hands", "W", other);
            else
            {
                var healer = (Permanent)game.Place(game.Bob, "Samite Healer");
                healer.ClearSummoningSickness();
                var ability = Assert.Single(healer.EffectiveAbilities.OfType<ActivatedAbility>());
                Assert.True(await game.ActivateAsync(game.Bob, ability, other));
            }
        }

        var context = game.Context(you);
        var bot = Bot(you, client: false);
        // A second proposal without playing the first looks like a failed cast to the same bot.
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            var decision = bot.ChoosePriorityActionAsync(context);
            Assert.True(decision.IsCompletedSuccessfully);
            Assert.IsType<PriorityAction.CastSpell>(decision.Result);
        }, beforeEachPass: () => bot = Bot(you, client: false));
        output.WriteLine($"Ten stack entries: {bytes.ObservedBytes:N0} bytes");
        bytes.AtMost(3_000_000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task NoDamageSkipsTheLegalTargetSearch(int pairs)
    {
        var control = (await Measure("Raise the Alarm")).ForGrowthBaseline();
        var remedy = await Measure("Remedy");
        output.WriteLine($"{pairs} pairs: Remedy {remedy.ObservedBytes:N0} bytes, Raise the Alarm {control:N0} bytes");
        remedy.AtMost(control + 8_000);

        async Task<AllocationMeasurement.Samples> Measure(string spell)
        {
            using var game = Table(2);
            for (var i = 0; i < pairs; i++)
            {
                game.Place(game.Alice, "Grizzly Bears");
                game.Place(game.Bob, "Plains");
            }

            game.AddMana(game.Alice, "1W");
            game.Place(game.Alice, spell, ZoneType.Hand);
            await Threat(game, game.Bob, "Opt", "U");
            await Threat(game, game.Bob, "Opt", "U");
            var bot = Bot(game.Alice, client: false);
            var context = game.Context();
            return AllocationMeasurement.MeasureBytes(() =>
            {
                var decision = bot.ChoosePriorityActionAsync(context);
                Assert.True(decision.IsCompletedSuccessfully);
                _ = decision.Result;
            });
        }
    }

    private static TestGame Table(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
    private static IPlayerAgent Bot(Player you, bool client) => client
        ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();

    private static Task<PriorityAction> Decide(TestGame game, Player you, IPlayerAgent bot) =>
        bot.ChoosePriorityActionAsync(game.Context(you));

    private static void Mana(TestGame game, Player you, bool lands, string floating, params string[] names)
    {
        if (lands)
            foreach (var name in names) game.Place(you, name);
        else
            game.AddMana(you, floating);
    }

    private static async Task Threat(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, targets));
    }
}
