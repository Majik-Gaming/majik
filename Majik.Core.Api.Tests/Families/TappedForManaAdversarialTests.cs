using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using ManaColor = Majik.Core.ValueObjects.ManaColor;
using ManaCost = Majik.Core.ValueObjects.ManaCost;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The corners of "tapped for mana" triggers: what counts as a tap, which mana was made, who receives it,
/// what a source that left or lost its abilities does, and payments that need the extra mana (CR 106.12a, 605.1b,
/// 605.4a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("what a payment counts when a watcher is sacrificed for the mana ability it watches: which spells are then refused")]
public sealed class TappedForManaAdversarialTests
{
    private const string Monument = "Forsaken Monument";

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task Tap(TestGame game, Player player, Permanent source, string? makes = null)
    {
        var ability = Payment.AbilitiesOf(source, game.Services.Effects)
            .First(a => makes is null || a.ManaGenerated == ManaCost.Parse(makes));
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
    }

    private static List<ManaColor> Pool(Player player) => [.. player.ManaPool.Units.Select(u => u.Color)];

    [Fact]
    public async Task ForColorless_OnlyTheColorlessAbilityOfAPainland()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        var colored = Put(game, game.Alice, "Adarkar Wastes");
        await Tap(game, game.Alice, colored, "{W}");
        Pool(game.Alice).Should().Equal(ManaColor.White);
        game.Alice.EmptyManaPool();
        var colorless = Put(game, game.Alice, "Adarkar Wastes");
        await Tap(game, game.Alice, colorless, "{C}");
        Pool(game.Alice).Should().Equal(ManaColor.Colorless, ManaColor.Colorless);
    }

    [Fact]
    public async Task ASourceOfThreeColorless_TriggersOnce()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        await Tap(game, game.Alice, Put(game, game.Alice, "Thran Dynamo"));
        game.Alice.ManaPool.Total.Should().Be(4);
    }

    [Fact]
    public async Task SacrificingAnEldraziSpawnWithoutTappingItGetsNothing()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        var spawn = TokenFactory.CreateEldraziSpawn(game.Alice, game.Services.Zones);
        await Tap(game, game.Alice, spawn);
        Pool(game.Alice).Should().Equal(ManaColor.Colorless);
    }

    [Fact]
    public async Task ManaFromASpellGetsNothing()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        Put(game, game.Alice, "Mana Flare");
        game.SetTurn(game.Alice);
        var ritual = game.Place(game.Alice, "Dark Ritual", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, ritual)).Should().BeTrue();
        await game.ResolveAsync();
        Pool(game.Alice).Should().Equal(ManaColor.Black, ManaColor.Black, ManaColor.Black);
    }

    // The engine has no replacement that doubles mana yet (Mana Reflection is not implemented), so the order is
    // judged against the one replacement it has: the bonus reads what was produced after it (CR 614.1a, 605.1b).
    [Fact]
    public async Task AReplacedProductionIsWhatTheBonusReads()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        Put(game, game.Alice, "Mana Flare");
        game.Enter(game.Alice, "Damping Sphere");
        await Tap(game, game.Alice, Put(game, game.Alice, "Ancient Tomb"));
        Pool(game.Alice).Should().Equal(ManaColor.Colorless, ManaColor.Colorless, ManaColor.Colorless);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoSourcesAddTwo_AndNeitherBonusTriggersTheOther(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        // Two of a source that is not legendary: a second Monument would be put away (CR 704.5j).
        Put(game, you, "Mirari's Wake");
        Put(game, you, "Mirari's Wake");
        await Tap(game, you, Put(game, you, "Wastes"));
        Pool(you).Should().Equal(ManaColor.Colorless, ManaColor.Colorless, ManaColor.Colorless);
    }

    [Fact]
    public async Task ADualLandUnderManaFlare_MakesOneMoreOfTheTypeItMadeThisTime()
    {
        using var game = new TestGame();
        Put(game, game.Alice, "Mana Flare");
        await Tap(game, game.Alice, Put(game, game.Alice, "Breeding Pool"), "{U}");
        Pool(game.Alice).Should().Equal(ManaColor.Blue, ManaColor.Blue);
    }

    [Fact]
    public async Task ABounceLandUnderManaFlare_AsksWhichTypeAndAddsOneOfThem()
    {
        using var game = new TestGame();
        Put(game, game.Alice, "Mana Flare");
        var aqueduct = Put(game, game.Alice, "Dimir Aqueduct");
        game.Script(game.Alice).QueueMode(0);
        await Tap(game, game.Alice, aqueduct);
        game.Alice.ManaPool.Total.Should().Be(3);
        Pool(game.Alice).Should().Contain([ManaColor.Blue, ManaColor.Black]);
    }

    [Fact]
    public async Task VernalBloomReadsTheLandsTypeNotTheMana()
    {
        using var game = new TestGame();
        Put(game, game.Alice, "Vernal Bloom");
        await Tap(game, game.Alice, Put(game, game.Alice, "Overgrown Tomb"), "{B}");
        Pool(game.Alice).Should().BeEquivalentTo([ManaColor.Black, ManaColor.Green]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChangingControl_MovesWhoGetsTheMana(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        var other = game.Players.First(p => p != you);
        var wake = Put(game, you, "Mirari's Wake");
        var mountain = Put(game, you, "Mountain");
        Put(game, you, "Gauntlet of Might");
        game.Services.Effects.Register(ControlEffects.Gain(wake, other));
        game.Services.Effects.Register(ControlEffects.Gain(mountain, other));
        await Tap(game, other, mountain);
        Pool(other).Should().HaveCount(3, "the taker's Wake and the Mountain's controller's Gauntlet bonus");
        you.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task ASourceThatLeftOrLostItsAbilitiesAddsNothing()
    {
        using var game = new TestGame();
        var monument = Put(game, game.Alice, Monument);
        var ancient = Put(game, game.Alice, "Zhur-Taa Ancient");
        game.Services.Triggers.AddSourceSuppression(ancient, source => ReferenceEquals(ancient, source));
        game.Leave(monument, ZoneType.Graveyard);
        await Tap(game, game.Alice, Put(game, game.Alice, "Wastes"));
        Pool(game.Alice).Should().Equal(ManaColor.Colorless);
    }

    [Fact]
    public async Task UnspentBonusManaIsLostAsTheStepEnds()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        await Tap(game, game.Alice, Put(game, game.Alice, "Wastes"));
        game.Alice.ManaPool.Total.Should().Be(2);
        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.End);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ColorlessCreaturesGetTheBonus(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        var other = game.Players.First(p => p != you);
        var colorless = (Creature)game.Place(you, "Memnite");
        var colored = (Creature)game.Place(you, "Grizzly Bears");
        var theirs = (Creature)game.Place(other, "Memnite");
        var token = TokenFactory.CreateEldraziSpawn(you, game.Services.Zones);
        var monument = Put(game, you, Monument);

        colorless.GetEffectivePower().Should().Be(3);
        colored.GetEffectivePower().Should().Be(2);
        theirs.GetEffectivePower().Should().Be(1);
        ((Creature)token).GetEffectivePower().Should().Be(2);

        game.Services.Effects.Register(ColorEffects.SetColors(colorless, Selector.Source, [ManaColor.Blue]));
        colorless.GetEffectivePower().Should().Be(1, "a creature that gains a color is not colorless (CR 105.2c, 613.1e)");
        game.Leave(monument, ZoneType.Graveyard);
        ((Creature)token).GetEffectivePower().Should().Be(0);
    }

    [Fact]
    public async Task ColorlessSpellsGainLife_AndColoredOnesDoNot()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Put(game, game.Alice, Monument);
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        game.AddMana(game.Alice, "CC");
        (await game.CastAsync(game.Alice, stone)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public async Task AutoPayUsesOneTapForBothSymbols_AndTakesNoDamage()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Put(game, game.Alice, Monument);
        var painland = Put(game, game.Alice, "Adarkar Wastes");
        var wastes = Put(game, game.Alice, "Wastes");
        var cost = TotalCost.Of([new ManaCostCost("{1}{C}")], game.Alice, ManaSpendContext.None);
        var context = new PaymentContext(game.Alice, game.Services.Effects, game.Services.EventBus);
        var plan = Payment.Propose(cost, context)!;
        plan.Activations.Should().ContainSingle("either land pays both symbols with the Monument");
        (await Payment.ExecuteAsync(cost, plan, context, game.Context())).Paid.Should().BeTrue();
        (wastes.IsTapped ^ painland.IsTapped).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ReversingAPaymentTakesBackTheBonus()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        var wastes = Put(game, game.Alice, "Wastes");
        var context = new PaymentContext(game.Alice, game.Services.Effects, game.Services.EventBus);
        var cost = TotalCost.Of([new ManaCostCost("{2}"), new FailsAfterMana()], game.Alice, ManaSpendContext.None);
        var plan = Payment.Propose(TotalCost.Of([new ManaCostCost("{2}")], game.Alice, ManaSpendContext.None), context)!;

        var receipt = await Payment.ExecuteAsync(cost, plan, context, game.Context());

        receipt.Paid.Should().BeFalse();
        wastes.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // Payable as the payment is declared, and no longer once mana is in the pool: it is reversed (CR 734.1).
    private sealed class FailsAfterMana : ICost
    {
        public string Description => "a cost that cannot be paid once mana is made";
        public bool CanPay(Player player) => player.ManaPool.IsEmpty;
        public bool SpendsOtherPermanent(object source) => false;
        public void Pay(Player player) { }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotCastsWhatOnlyTheBonusCanPay(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        game.SetTurn(you);
        Put(game, you, Monument);
        Put(game, you, "Wastes");
        var stone = game.Place(you, "Mind Stone", ZoneType.Hand);
        var bot = new BotPlayerAgent(you, new BotConfig("generic", PrioritySearchEnabled: false));
        var action = await bot.ChoosePriorityActionAsync(game.Context());
        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().Be(stone);
    }

    [Fact]
    public async Task BasaltMonolithWithTheMonument_UntapsAndMakesMoreEachTime()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        var monolith = Put(game, game.Alice, "Basalt Monolith");
        await Tap(game, game.Alice, monolith);
        game.Alice.ManaPool.Total.Should().Be(4);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void DevoidAndFaceDownCreaturesAreColorless(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        var devoid = (Creature)game.Place(you, "Eldrazi Skyspawner");
        var hidden = (Creature)game.Place(you, "Grizzly Bears");
        hidden.MarkFaceDown();
        var before = (devoid.GetEffectivePower(), hidden.GetEffectivePower());
        Put(game, you, Monument);

        (devoid.GetEffectivePower(), hidden.GetEffectivePower()).Should().Be((before.Item1 + 2, before.Item2 + 2));
    }

    // Zhur-Taa Ancient sacrificed for mana: what was tapped before it left got its bonus, what is tapped after does not.
    [Fact]
    public async Task ASourceSacrificedInTheMiddleOfAPayment_CountsOnlyForTheTapsBeforeIt()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var ancient = Put(game, game.Alice, "Zhur-Taa Ancient");
        var altar = Put(game, game.Alice, "Phyrexian Altar");
        var forest = Put(game, game.Alice, "Forest");
        await Tap(game, game.Alice, forest);
        await Tap(game, game.Alice, altar, "{G}");
        ancient.Zone.Should().Be(ZoneType.Graveyard);
        await Tap(game, game.Alice, Put(game, game.Alice, "Forest"));
        game.Alice.ManaPool.Total.Should().Be(4, "two, one and one: the Ancient has left");
    }

    /// <summary>A trigger source given up for the very tap it watches is gone as the mana is made (CR 106.12a): the
    /// payment doesn't count its mana, so a spell that needs it is not offered, and one another creature can pay for is
    /// (CR 601.2g).</summary>
    [Theory]
    [InlineData("Sign in Blood", true, "Zhur-Taa Ancient")]
    [InlineData("Geralf's Messenger", false, "Zhur-Taa Ancient")]
    [InlineData("Phyrexian Arena", false, "Groundchuck & Dirtbag")]
    [InlineData("Geralf's Messenger", true, "Zhur-Taa Ancient", "Memnite")]
    [InlineData("Geralf's Messenger", true, "Zhur-Taa Ancient", "Swamp")]
    [InlineData("Geralf's Messenger", true, "Mana Flare", "Memnite")]
    public async Task ASourceSacrificedForTheTapItWatches_IsNotCounted(string spell, bool castable, params string[] others)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var board = others.Select(name => Put(game, game.Alice, name)).ToList();
        var tower = Put(game, game.Alice, "Phyrexian Tower");
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        var cost = TotalCost.ForCast(card, game.Alice, game.Players);
        Payment.IsPayable(cost, new PaymentContext(game.Alice, game.Services.Effects, game.Services.EventBus))
            .Should().Be(castable, "the offer counts what the Tower's activation will make");
        if (!castable) return;

        // The Tower is named first; the payment finds the order that pays.
        game.Script(game.Alice).QueueManaFrom([tower, .. board.Where(c => c.Name == "Swamp")]);
        if (spell == "Sign in Blood") game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        tower.IsTapped.Should().BeTrue();
    }

    /// <summary>The type of the extra mana is asked in words that say mana is being added (CR 106.12a), and the answer
    /// is the mana the player gets.</summary>
    [Theory]
    [InlineData("Add {U}", 2, 1)]
    [InlineData("Add {B}", 1, 2)]
    public async Task TheTypeQuestionSaysWhatItAdds(string wanted, int blue, int black)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Mana Flare", "Dimir Aqueduct"]), new Seat());
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Battlefield, "Dimir Aqueduct");
        List<string>? asked = null;
        List<ManaColor>? made = null;
        var tapped = false;
        table.Observe = p =>
        {
            if (p.ModeOptions is not { Count: > 0 } options) return;
            asked = [.. options.Select(o => o.Text)];
            table.ModeAnswer = asked.IndexOf(wanted);
        };
        await table.RunAsync(p =>
        {
            if (!p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || facade.CurrentPhase != Majik.Core.StateMachine.StepStateType.PreCombatMain) return null;
            if (tapped)
            {
                made ??= Pool(table.Alice);
                return null;
            }
            tapped = true;
            return new ActivateManaAbilityCommand(land.InstanceId, "U");
        }, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        asked.Should().Equal("Add {U}", "Add {B}");
        made.Should().NotBeNull();
        made!.Count(c => c == ManaColor.Blue).Should().Be(blue);
        made!.Count(c => c == ManaColor.Black).Should().Be(black);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGameSavedWithTheBonusInThePoolReplaysIt(int seats)
    {
        LiveTable Position()
        {
            var payer = new Seat(Hand: ["Mind Stone"], Battlefield: [Monument, "Wastes"]);
            return seats == 2 ? LiveTable.Create(payer, new Seat()) : LiveTable.Create(payer, new(), new(), new());
        }
        var table = Position();
        using var facade = table.Facade;
        var wastes = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Wastes");
        var stone = table.In(table.Alice, ZoneType.Hand, "Mind Stone");
        GameSnapshot? snapshot = null;
        var tapped = false;
        var cast = false;
        await table.RunAsync(p =>
        {
            if (!p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || facade.CurrentPhase != Majik.Core.StateMachine.StepStateType.PreCombatMain) return null;
            if (!tapped)
            {
                tapped = true;
                return new ActivateManaAbilityCommand(wastes.InstanceId, "C");
            }
            if (cast) return null;
            cast = true;
            snapshot = facade.SaveSnapshot();
            return LiveTable.Cast(stone);
        }, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        stone.Zone.Should().Be(ZoneType.Battlefield, "{2} is in the pool from one tap");
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot!))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        restored.Alice.ManaPool.Total.Should().Be(2);
    }

    [Fact]
    public async Task TheBotDoesNotKeepTappingAndUntappingAMonolith()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Put(game, game.Alice, Monument);
        Put(game, game.Alice, "Basalt Monolith");
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("generic", PrioritySearchEnabled: false));
        var taken = 0;
        while (taken < 10)
        {
            var action = await bot.ChoosePriorityActionAsync(game.Context());
            if (action is PriorityAction.PassAction) break;
            (await game.ActAsync(game.Alice, action)).Should().BeTrue();
            await game.ResolveAsync();
            taken++;
        }
        taken.Should().BeLessThan(10);
    }

    // Twelve equal lands: the Monument may at most double the bytes of a warm search, and doubling the sources with a
    // Monument leaves the search near linear.
    [Fact]
    public void TheBonusSearchScalesWhenItsSourcesDouble()
    {
        AllocationMeasurement.Samples Measure(int lands, bool withMonument = true)
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            if (withMonument) Put(game, game.Alice, Monument);
            for (var i = 0; i < lands; i++) Put(game, game.Alice, "Wastes");
            var context = new PaymentContext(game.Alice, game.Services.Effects, game.Services.EventBus);
            var cost = TotalCost.Of([new ManaCostCost($"{{{lands}}}")], game.Alice, ManaSpendContext.None);
            Payment.Propose(cost, context).Should().NotBeNull();
            return AllocationMeasurement.MeasureBytes(() => Payment.Propose(cost, context));
        }

        var half = Measure(6).ForGrowthBaseline("Payment with 6 sources.");
        var full = Measure(12);
        full.AtMost(half * 2, $"Payment with 12 sources against {half:N0} bytes for 6.");
        var plain = Measure(12, withMonument: false).ForGrowthBaseline("Payment with 12 sources and no Monument.");
        full.AtMost(plain * 2, $"Payment with the Monument against {plain:N0} bytes without it.");
    }

    [Theory]
    [InlineData("Mana Flare")]
    [InlineData(Monument)]
    public async Task AForkAddsTheSameMana_AndTheOriginalIsUntouched(string source)
    {
        using var game = new TestGame();
        Put(game, game.Alice, source);
        var wastes = Put(game, game.Alice, "Wastes");
        var copy = SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            Majik.Core.CardData.EmbeddedCardRepository.Shared);
        var mine = (Permanent)copy.Game.TryGet(wastes.Ref)!;
        var player = mine.Controller!;
        var ability = Payment.AbilitiesOf(mine, copy.Game.Services.Effects).First();
        using (copy.Game.EnterScope())
            new Majik.Core.Services.ManaAbilityActivator(copy.Game.Services.EventBus, copy.Game.Services.Triggers)
                .ActivateManaAbility(ability, player);
        player.ManaPool.Total.Should().Be(2);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        wastes.IsTapped.Should().BeFalse();
    }
}
