using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MaySacrificeInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HarvesterTrollCanPayWithALand(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var land = game.Place(game.Alice, "Forest");
        var troll = (Permanent)game.Enter(game.Alice, "Harvester Troll");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            Assert.Equal(2, candidates.Count);
            Assert.Contains(land, candidates);
            Assert.Contains(troll, candidates);
            return [land];
        });

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(2, troll.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForbiddenCreatureDoesNotMakeTheOfferPayable(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var source = Source(game);
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(RuleEffects.CantBeSacrificed(source, Selector.Permanents(ObjectFilter.Is(CardSubtype.Bear))));
        var log = new DecisionLog();
        log.Attach(game.Game);
        await CastShock(game);
        var hand = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();
        Assert.Empty(Offers(log));
        Assert.Equal(hand, game.Alice.Zones.Hand.Count);
        Assert.Equal(ZoneType.Battlefield, fodder.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ThePaidObjectSuppliesItsFormerPowerAfterItMoves(int seats, bool exile)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var frame = TriggerProductGame.Frame(OnCast, Draw);
        var price = Assert.IsType<EffectDef.MayPay>(frame.Effect).Price;
        frame = frame with { Effect = new EffectDef.MayPay(price, new EffectDef.GainLife(new QuantityDef.SacrificedPower())) };
        game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Last Known Power", "", 2, 4).WithAbility(frame).Build(), game.Alice));
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) fodder.Counters.Add(CounterType.PlusOnePlusOne, 2);
        if (exile) await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        var life = game.Alice.LifeTotal;

        await CastShock(game);
        await game.ResolveAsync();

        Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(life + 4, game.Alice.LifeTotal);
        Assert.Same(fodder, Assert.Single(sacrifices).SacrificedCard);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ACounteredTriggerIsUnpaidButAReplacementCanPreventThePaidMove(int seats, bool counter)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        Source(game);
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(game.Alice).QueueYesNo(true);
        if (!counter)
            game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, fodder), (_, _) => null));

        await CastShock(game);
        if (counter)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
            Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top)));
        }
        var hand = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();

        Assert.Equal(counter ? 0 : 1, Offers(log).Count());
        Assert.Equal(ZoneType.Battlefield, fodder.Zone);
        // CR 118.11: a replacement can suppress the committed move while the payment counts.
        Assert.Equal(hand + (counter ? 0 : 1), game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachCopyMakesItsOwnOfferUsingWhatsLeft(int seats)
    {
        using var game = New(seats);
        var head = OpponentAttackThresholdInAGameTests.Head;
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Copied Sacrifice", "", 2, 4)
                .WithAbility(TriggerProductGame.Frame(head, Draw)).Build(), game.Alice));
        var first = (Permanent)game.Place(game.Alice, "Goblin Piker");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            Assert.Equal(2, candidates.Count);
            Assert.Contains(first, candidates);
            Assert.Contains(second, candidates);
            return [first];
        });
        var hand = game.Alice.Zones.Hand.Count;
        await new OpponentAttackEventGame().Cause(game, game.Alice, source, head, () =>
        {
            using var scope = game.Game.EnterScope();
            var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Alice, game.Services.EventBus);
            return _ => Assert.Equal(hand + 2, game.Alice.Zones.Hand.Count);
        });
        Assert.Equal(2, Offers(log).Count());
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSacrificeIsSeenBeforeTheDrawAndItsTriggerWaits(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        Source(game);
        var watcher = game.Place(game.Bob, "Falkenrath Noble");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var fodder = game.Place(game.Alice, "Grizzly Bears");
        var atSacrifice = new List<int>();
        var atTrigger = new List<int>();
        game.Services.EventBus.Subscribe<PermanentSacrificedEvent>(e =>
        {
            if (e.SacrificedCard == fodder) atSacrifice.Add(game.Alice.Zones.Hand.Count);
        });
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility ability && ability.Source == watcher)
                atTrigger.Add(game.Alice.Zones.Hand.Count);
        });
        game.Script(game.Alice).QueueYesNo(true);
        await CastShock(game);
        var before = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();

        Assert.Equal([before], atSacrifice);
        Assert.Equal([before + 1], atTrigger);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheReceiptNamesTheExactOriginalAndResultingObjects(int seats, bool exile)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, "Mind Stone");
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var original = fodder.Ref;
        if (exile) await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var frame = Assert.IsType<EffectDef.MayPay>(TriggerProductGame.Frame(OnCast, Draw).Effect);
        PaymentReceipt? receipt = null;
        var ability = new ActivatedAbility(source, game.Alice, effects: [new Effect("offer a sacrifice", async resolution =>
        {
            var cost = frame.Price.Bind(new CostContext(source, game.Alice) { Resolving = true });
            receipt = await ResolutionPayment.PayWithReceiptAsync(
                PaymentOffer.MayPay(game.Alice, ManaCost.Zero, source, null, BotIntent.None, [cost]), resolution);
        })]);
        source.AddAbility(ability);
        game.Script(game.Alice).QueueYesNo(true);

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.True(receipt?.Paid);
        var payment = Assert.Single(Assert.Single(receipt!.PaidObjects).Objects);
        Assert.Equal(original, payment.Object);
        Assert.Equal(ZoneType.Battlefield, payment.View.Zone);
        Assert.Equal(fodder.Ref, payment.Result);
        Assert.NotEqual(original, payment.Result);
        Assert.NotEqual(other.Ref, payment.Result);
        Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, payment.Destination);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task BothBotsGiveUpTheCheapTokenForACardAndKeepTheMaker(int seats, bool clientBot, bool cheap)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        Source(game);
        var maker = (Permanent)game.Place(game.Alice, "Siege-Gang Commander");
        var token = Assert.Single(TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, cheap ? "Memnite" : "Hill Giant"),
            game.Bob, 1, game.Services.Zones));
        using (game.Game.EnterScope()) token.ChangeController(game.Alice);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await CastShock(game);
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();

        var question = Assert.Single(Offers(log));
        Assert.Equal(cheap, Assert.IsType<bool>(Assert.Single(log.Entries, entry => entry.Decision == question).Answer));
        Assert.Equal(cheap ? 1 : 0, draws.Count(draw => draw.Player == game.Alice));
        Assert.Equal(ZoneType.Battlefield, maker.Zone);
        if (cheap)
        {
            var sacrifice = Assert.Single(sacrifices);
            Assert.Same(token, sacrifice.SacrificedCard);
            Assert.Same(game.Alice, sacrifice.SacrificingPlayer);
            Assert.True(sacrifice.WasToken);
        }
        else Assert.Empty(sacrifices);
    }
}
