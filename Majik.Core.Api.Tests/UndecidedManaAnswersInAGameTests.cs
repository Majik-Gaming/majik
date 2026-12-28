using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class UndecidedManaAnswersInAGameTests
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(2, 3)]
    [InlineData(4, null)]
    [ExpectsContainedFault]
    public async Task ACastAcceptsTwoUsesOfTheSameNamedOutlet(int seats, int? limit)
    {
        using var budget = limit is int cap ? ManaPaymentResolver.WithStateCap(cap) : null;
        var alice = new Seat(Hand: ["Dragon Fodder"], Battlefield: ["Phyrexian Altar", "Grizzly Bears", "Runeclaw Bear"]);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Dragon Fodder");
        var outlet = table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Altar");
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        var asked = false;
        table.ManaAnswer = prompt =>
        {
            asked = true;
            Assert.False(prompt.ManaPayment!.AutoPayAvailable);
            Assert.Contains(prompt.ManaPayment.PayableSources!, source => source.PermanentId == outlet.InstanceId);
            return new ChooseManaCommand([outlet.InstanceId, outlet.InstanceId, outlet.InstanceId]);
        };
        table.ManaAnswerAfterRefusal = _ => new ChooseManaCommand([outlet.InstanceId]);
        var sent = false;
        await table.RunAsync(prompt =>
        {
            if (sent || !table.AliceTurn || !table.IsMain) return null;
            sent = true;
            var cast = Assert.Single(prompt.LegalActions!.CastOptions!, option =>
                option.CardInstanceId == spell.InstanceId);
            return new CastSpellCommand(spell.InstanceId, [], null, null, cast.Id);
        });

        Assert.True(asked);
        Assert.Contains("Those sources cannot pay all of", Assert.Single(table.Problems));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2, null)]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [ExpectsContainedFault]
    public async Task AnXSpellChecksTheSubmittedAmountAfterAnInterruptedSuggestion(int seats, int? limit)
    {
        using var budget = limit is int cap ? ManaPaymentResolver.WithStateCap(cap) : null;
        var alice = new Seat(Hand: ["Hangarback Walker"], Battlefield: ["Phyrexian Altar", "Grizzly Bears", "Runeclaw Bear"]);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Hangarback Walker");
        var outlet = table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Altar");
        table.XAnswer = 1;
        table.ManaAnswer = _ => new ChooseManaCommand([outlet.InstanceId, outlet.InstanceId]);
        var sent = false;
        await table.RunAsync(prompt =>
        {
            if (sent || !table.AliceTurn || !table.IsMain) return null;
            sent = true;
            return LiveTable.Cast(spell);
        });

        Assert.Empty(table.Problems);
        var amount = Assert.Single(table.Prompts, prompt => prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)));
        if (limit is not null) Assert.Null(amount.MaxX);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    [Fact]
    [ExpectsContainedFault]
    public void FloatingManaAndLifeAreCheckedBeforeSearchingEarlierSplits()
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 0);
        using var diagnostics = EngineDiagnostics.Collect();
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "G");

        var mana = new ManaAvailability(PaymentContext.For(game.Alice));
        Assert.Equal(ManaAffordability.Payable, mana.CanPayWithAnySource(ManaCost.Parse("{1}{B/P}"), ManaSpendContext.None));
        Assert.Empty(diagnostics.Faults);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsContainedFault]
    public async Task AnAutomatedSeatAnswersAStoppedPaymentOnlyOnce(bool clientBot)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 0);
        using var diagnostics = EngineDiagnostics.Collect();
        var payer = game.Alice;
        var forest = game.Place(payer, "Forest");
        var filter = game.Place(payer, "Unknown Shores");
        IPlayerAgent bot = clientBot ? new Majik.Bot.BotPlayerAgent(payer, new Majik.Bot.BotConfig("Default"))
            : new HeuristicBotAgent();
        game.SetAgent(payer, bot);
        var cost = TotalCost.OfMana(ManaCost.Parse("{R}"), ManaSpendContext.None);
        var request = new PaymentRequest(cost, PaymentContext.For(payer), null);
        Assert.Equal(ManaAffordability.Stopped, request.Affordability);

        var answer = await bot.ChoosePaymentAsync(game.Context(payer), request);

        Assert.True(answer.IsCancelled || request.Check(answer) is null);
        Assert.StartsWith("Ordered mana search limit", Assert.Single(diagnostics.Faults).Context);
        Assert.All(new[] { forest, filter }, source => Assert.False(Assert.IsAssignableFrom<Majik.Core.Cards.Permanent>(source).IsTapped));
        Assert.Equal(0, payer.ManaPool.Total);
    }

    // CR 601.2g, 602.5b. The condition holds, but the board can't be projected past the sacrifice that funds the ability.
    [Theory]
    [InlineData(false, ManaAffordability.Payable)]
    [InlineData(true, ManaAffordability.Stopped)]
    [ExpectsContainedFault]
    public async Task AConditionThatCannotBeProjectedIsNoRefusal(bool unprojected, ManaAffordability expected)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Grizzly Bears");
        for (var i = 0; i < 2; i++) Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Forest")).Tap();
        var host = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Darksteel Ingot"));
        host.AddAbility(new ManaAbility(host, game.Alice, ManaCost.Parse("{G}{G}{G}"),
            ManaRead.Controls(host, new ObjectFilter.HasCardType(CardType.Land), 2), ManaAbilityCosts.PayMana(ManaCost.Parse("{1}"))));
        if (unprojected) game.Services.Effects.Register(new UnprojectedLandControl());
        var cost = ManaCost.Parse("{G}{G}{G}");
        var context = PaymentContext.For(game.Alice);

        Assert.Equal(expected, new ManaAvailability(context).CanPayWithAnySource(cost, ManaSpendContext.None));
        var problem = new PaymentRequest(TotalCost.OfMana(cost, ManaSpendContext.None), context, null).CheckSources([altar, host]);
        if (unprojected) Assert.Contains("could not verify", problem!.Text);
        else Assert.Null(problem);

        foreach (var ability in new[] { altar.Abilities.OfType<ManaAbility>().First(), host.Abilities.OfType<ManaAbility>().Last() })
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility((ICard)ability.Source, ability)));
        Assert.Equal(cost, ManaCost.Parse(string.Concat(Enumerable.Repeat("{G}", game.Alice.ManaPool.Counts.Green))));
    }

    // Says that it can change who controls a land, not when.
    private sealed class UnprojectedLandControl : ContinuousEffect
    {
        internal override ContinuousEffectDef PaymentFootprint { get; } =
            new(Selector.Permanents(new ObjectFilter.HasCardType(CardType.Land)),
                [new LayerPart.Control(PlayerSelector.You)], DurationDef.Indefinite);
        public override Layer Layer => Layer.Control;
        public override bool AppliesTo(Creature creature) => false;
        public override void Apply(CreatureCharacteristics chars) { }
    }

    [Theory]
    [InlineData(6101)]
    [InlineData(6102)]
    [ExpectsContainedFault]
    public void LimitedAndFullSearchesAgreeOnDefiniteAnswers(int seed)
    {
        var random = new System.Random(seed);
        for (var i = 0; i < 24; i++)
        {
            using var game = new TestGame(seed: seed + i);
            var player = game.Alice;
            var outlet = game.Place(player, "Phyrexian Altar");
            for (var n = random.Next(1, 4); n > 0; n--) game.Place(player, "Grizzly Bears");
            if (random.Next(2) == 0) game.Place(player, "Forest");
            var cost = ManaCost.Parse(new string('R', random.Next(1, 5)));
            var request = new PaymentRequest(TotalCost.OfMana(cost, ManaSpendContext.None), PaymentContext.For(player), null);
            var named = Enumerable.Repeat(outlet, random.Next(1, 4)).ToArray();
            var full = new ManaAvailability(PaymentContext.For(player)).CanPayWithAnySource(cost, ManaSpendContext.None);
            var fullNamed = request.CheckSources(named);
            using var cap = ManaPaymentResolver.WithStateCap(i % 3);
            var limited = new ManaAvailability(PaymentContext.For(player)).CanPayWithAnySource(cost, ManaSpendContext.None);
            var limitedNamed = request.CheckSources(named);

            if (limited != ManaAffordability.Stopped) Assert.Equal(full, limited);
            if (limitedNamed?.Kind != ManaPaymentProblemKind.NeedsChoice)
                Assert.Equal(fullNamed?.Kind, limitedNamed?.Kind);
        }
    }
}
