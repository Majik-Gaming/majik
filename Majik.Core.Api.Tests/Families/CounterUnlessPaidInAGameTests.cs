using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("which counters a bot keeps when their price would simply be paid, and which rider is worth casting them for anyway")]
public sealed class CounterUnlessPaidInAGameTests
{
    [Fact]
    public void ConvoluteHasAWholePrintedDefinition() =>
        Assert.NotNull(DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName("Convolute")!).Card);

    [Theory]
    [InlineData(2, 4, true)]
    [InlineData(2, 4, false)]
    [InlineData(4, 4, true)]
    [InlineData(4, 4, false)]
    [InlineData(4, 3, false)]
    public async Task ConvoluteOffersExactlyFourDuringResolution(int seats, int lands, bool pay)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob);
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        Assert.True(await game.CastAsync(game.Bob, bears));
        var target = game.Services.Stack.Top!;
        var forests = Enumerable.Range(0, lands).Select(_ => (Permanent)game.Place(game.Bob, "Forest")).ToArray();
        var counter = game.Place(game.Alice, "Convolute", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        var payer = game.Script(game.Bob);
        payer.QueueYesNo(pay);
        var log = Observe(game);

        Assert.True(await game.CastAsync(game.Alice, counter, target));
        Assert.Empty(Offers(log));
        await game.ResolveAsync();

        if (lands == 4)
        {
            var offer = Assert.Single(Offers(log));
            Assert.Same(game.Bob, offer.Payer);
            Assert.Equal(4, offer.Mana.TotalValue);
        }
        else Assert.Empty(Offers(log));
        Assert.All(forests, land => Assert.Equal(pay, land.IsTapped));
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Graveyard, bears.Zone);
    }

    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(2, 0, false)]
    [InlineData(4, 3, true)]
    [InlineData(4, 3, false)]
    public async Task SyncopateUsesAnnouncedXAndExilesOnlyOnRefusal(int seats, int x, bool pay)
    {
        using var game = Table(seats);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        var log = new DecisionLog();
        log.Attach(game.Game);
        if (x > 0) game.AddMana(game.Bob, new string('C', x));
        game.Script(game.Bob).QueueYesNo(pay);

        await Counter(game, "Syncopate", "U" + new string('C', x), spell, x);
        Assert.Empty(log.Entries.Select(e => e.Decision).OfType<YesNo>());
        await game.ResolveAsync();

        var asked = Assert.Single(log.Entries.Select(e => e.Decision).OfType<YesNo>());
        Assert.Same(game.Bob, asked.Offer?.Payer);
        Assert.Equal(x, asked.Offer!.Mana.TotalValue);
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Exile, spell.Card.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task EachCopyOffersItsInheritedXAgainstItsOwnTarget(int x)
    {
        using var game = Table(4);
        var bears = await Creature(game, "Grizzly Bears", "1G");
        var opt = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        await Counter(game, "Syncopate", "U" + new string('C', x), bears, x);
        var original = game.Services.Stack.Top!;
        var copier = game.Place(game.Carol, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Carol, "RR");
        game.Script(game.Carol).QueueTargets([original]);
        game.Script(game.Carol).QueueTargets([opt]);
        Assert.True(await game.CastAsync(game.Carol, copier));
        if (x > 0) game.AddMana(game.Bob, new string('C', x));
        game.Script(game.Bob).QueueYesNo(true);
        if (x == 0) game.Script(game.Bob).QueueYesNo(false);
        var log = new DecisionLog();
        log.Attach(game.Game);

        await game.ResolveAsync();

        var payments = log.Entries.Select(e => e.Decision).OfType<YesNo>().Where(q => q.Offer is not null).ToArray();
        Assert.Equal(x == 0 ? 2 : 1, payments.Length);
        Assert.All(payments, question => Assert.Equal(x, question.Offer!.Mana.TotalValue));
        Assert.Same(opt, payments[0].Offer!.AtStake);
        Assert.Equal(ZoneType.Graveyard, opt.Card.Zone);
        Assert.Equal(ZoneType.Exile, bears.Card.Zone);
    }

    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    public async Task StymiedHopesScriesWithALegalTargetRegardlessOfPayment(int seats, bool pay, bool targetLeaves)
    {
        using var game = Table(seats);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        game.AddMana(game.Bob, "C");
        game.Script(game.Bob).QueueYesNo(pay);
        await Counter(game, "Stymied Hopes", "1U", spell);
        if (targetLeaves) await Counter(game, "Counterspell", "UU", spell);
        var log = new DecisionLog();
        log.Attach(game.Game);

        await game.ResolveAsync();

        Assert.Equal(targetLeaves ? 0 : 1, log.Entries.Count(e => e.Decision is YesNo { Offer: not null }));
        Assert.Equal(targetLeaves ? 0 : 1, log.Entries.Count(e => e.Decision.Context.Reason == DecisionReason.Scry));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task NoMoreLiesCannotExileAnUncounterableSpell(int seats, bool pay)
    {
        using var game = Table(seats);
        var spell = await Creature(game, "Carnage Tyrant", "4GG");
        game.AddMana(game.Bob, "CCC");
        game.Script(game.Bob).QueueYesNo(pay);
        var log = Observe(game);

        await Counter(game, "No More Lies", "WU", spell);
        await game.ResolveAsync();

        Assert.Same(game.Bob, Assert.Single(Offers(log)).Payer);
        Assert.Equal(ZoneType.Battlefield, spell.Card.Zone);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [SecondEffectCase]
    public async Task ASpellCastFromAnotherSeatsExileOffersPaymentToItsController(int seats, bool pay)
    {
        using var game = Table(seats);
        var card = game.Place(game.Carol, "Grizzly Bears", ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Bob, PermittedCastPrice.ItsManaCost);
        game.SetTurn(game.Bob);
        var way = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(cast => cast.Card == card).Cost;
        game.AddMana(game.Bob, "1G");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: way)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(game.Carol, card.Owner);
        Assert.Same(game.Bob, spell.Controller);
        game.AddMana(game.Bob, "CCC");
        game.AddMana(game.Carol, "CCC");
        game.Script(game.Bob).QueueYesNo(pay);
        var log = Observe(game);

        await Counter(game, "No More Lies", "WU", spell);
        await game.ResolveAsync();

        Assert.Same(game.Bob, Assert.Single(Offers(log)).Payer);
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Exile, card.Zone);
    }

    [Fact]
    public async Task ForkedTaxChoicesLeaveTheParentGameWaiting()
    {
        using var game = Table(4);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        await Counter(game, "Convolute", "2U", spell);
        game.AddMana(game.Bob, "CCCC");

        var declined = Fork(game.Game, false);
        var paid = Fork(declined.Game, true);
        using (paid.Driver.Open()) await paid.Driver.PriorityRoundAsync();
        using (declined.Driver.Open()) await declined.Driver.PriorityRoundAsync();

        Assert.Equal(ZoneType.Battlefield, paid.State.CardMap[spell.Card.InstanceId].Zone);
        Assert.Equal(ZoneType.Graveyard, declined.State.CardMap[spell.Card.InstanceId].Zone);
        Assert.Equal(ZoneType.Stack, spell.Card.Zone);
        Assert.Equal(4, game.Bob.ManaPool.Units.Count());

        static SandboxGame Fork(Majik.Core.Game.Game source, bool answer) =>
            SandboxGame.From(source.Players, new GameRandom(7126), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueYesNo(answer);
                return script;
            }, source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(4, 100)]
    public async Task CountervailingWindsCountsTheCastersGraveyardAtResolution(int seats, int count)
    {
        using var game = Table(seats);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        await Counter(game, "Countervailing Winds", "2U", spell);
        for (var i = 0; i < count; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        if (count > 0) game.AddMana(game.Bob, new string('C', count));
        game.Script(game.Bob).QueueYesNo(false);
        var log = Observe(game);

        await game.ResolveAsync();

        Assert.Equal(count, Assert.Single(Offers(log)).Mana.TotalValue);
        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task SpellRuptureUsesCurrentGreatestPowerOfItsCastersCreatures(int seats, bool pay)
    {
        using var game = Table(seats);
        var target = await Creature(game, "Grizzly Bears", "1G");
        game.Place(game.Bob, "Craw Wurm");
        game.Place(game.Alice, "Hill Giant");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await Counter(game, "Spell Rupture", "1U", target);
        for (var i = 0; i < 2; i++)
            Majik.Core.Services.CountersService.Add(bear, Majik.Core.Counters.CounterType.PlusOnePlusOne);
        game.AddMana(game.Bob, "CCCC");
        game.Script(game.Bob).QueueYesNo(pay);
        var log = Observe(game);

        await game.ResolveAsync();

        Assert.Equal(4, Assert.Single(Offers(log)).Mana.TotalValue);
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Graveyard, target.Card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RuneSnagAddsTwoForEachMatchingCardInAnyGraveyard(int seats)
    {
        using var game = Table(seats);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        game.Place(game.Alice, "Rune Snag", ZoneType.Graveyard);
        game.Place(game.Players[^1], "Rune Snag", ZoneType.Graveyard);
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        game.Place(game.Bob, "Rune Snag", ZoneType.Hand);
        game.AddMana(game.Bob, "CCCCCC");
        game.Script(game.Bob).QueueYesNo(true);
        var log = Observe(game);

        await Counter(game, "Rune Snag", "1U", spell);
        await game.ResolveAsync();

        Assert.Equal(6, Assert.Single(Offers(log)).Mana.TotalValue);
        Assert.Equal(ZoneType.Battlefield, spell.Card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task RethinkCountsBothXPipsInTheTargetSpellsManaValue(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueX(3);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Walking Ballista", ZoneType.Hand), "CCCCCC");
        game.AddMana(game.Bob, "CCCCCC");
        game.Script(game.Bob).QueueYesNo(false);
        var log = Observe(game);

        await Counter(game, "Rethink", "2U", spell);
        await game.ResolveAsync();

        Assert.Equal(6, Assert.Single(Offers(log)).Mana.TotalValue);
        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCounterPriceWontTakeSpellOnlyManaOrCommitACancelledPayment(bool cancel)
    {
        using var game = Table(4);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        var land = (Permanent)game.Place(game.Bob, cancel ? "Forest" : "Ancient Ziggurat");
        game.Script(game.Bob).QueueYesNo(true);
        if (cancel) game.Script(game.Bob).QueueMana(PaymentAnswer.Cancelled);
        var log = Observe(game);

        await Counter(game, "Force Spike", "U", spell);
        await game.ResolveAsync();

        Assert.Equal(cancel ? 1 : 0, Offers(log).Count());
        Assert.False(land.IsTapped);
        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartureDuringManaPaymentRechecksTheUnpaidPrice(bool payerLeaves)
    {
        using var game = Table(4);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        var forest = (Permanent)game.Place(game.Bob, "Forest");
        var countered = game.Record<SpellCounteredEvent>();
        var log = Observe(game);
        var leaving = payerLeaves ? game.Bob : game.Carol;
        Task? departure = null;
        var script = game.Script(game.Bob);
        script.QueueYesNo(true);
        script.QueueMana(request =>
        {
            departure = game.Game.ConcedeWhenNextChecked(leaving);
            return request.AnswerFrom([forest]);
        });
        if (!payerLeaves) script.QueueManaFrom(forest);

        await Counter(game, "Force Spike", "U", spell);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(leaving.HasLost);
        Assert.Empty(countered);
        Assert.Single(Offers(log));
        Assert.Equal(!payerLeaves, forest.IsTapped);
        if (!payerLeaves) Assert.Equal(ZoneType.Battlefield, spell.Card.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AResolvingTaxBotBuysARealSave(bool shipped, bool protectedSpell)
    {
        using var game = Table(4);
        var spell = protectedSpell ? await Creature(game, "Carnage Tyrant", "4GG") : await Creature(game, "Grizzly Bears", "1G");
        await Counter(game, "Force Spike", "U", spell);
        game.AddMana(game.Bob, "C");
        game.SetAgent(game.Bob, MakeBot(game.Bob, shipped));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, spell.Card.Zone);
        Assert.Equal(protectedSpell ? 1 : 0, game.Bob.ManaPool.Units.Count());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACastingTaxBotSeesTheOpponentsUntappedMana(bool shipped, bool payable)
    {
        using var game = Table(4);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        var spike = game.Place(game.Alice, "Force Spike", ZoneType.Hand);
        game.Place(game.Alice, "Island");
        game.AddMana(game.Alice, "U");
        if (payable) game.Place(game.Bob, "Forest");
        game.SetAgent(game.Alice, MakeBot(game.Alice, shipped));

        await game.ResolveAsync();

        Assert.Equal(payable ? ZoneType.Hand : ZoneType.Graveyard, spike.Zone);
        Assert.Equal(payable ? ZoneType.Battlefield : ZoneType.Graveyard, spell.Card.Zone);
    }

    // CR 107.3a: a player at 1 life is no reason to ask for only {1} when the bot can ask for {5}.
    [Theory]
    [InlineData(false, "Syncopate", ZoneType.Exile)]
    [InlineData(true, "Syncopate", ZoneType.Exile)]
    [InlineData(false, "Condescend", ZoneType.Graveyard)]
    [InlineData(true, "Condescend", ZoneType.Graveyard)]
    public async Task ACastingTaxBotAnnouncesTheXItJudgedTheCastWith(bool shipped, string name, ZoneType end)
    {
        using var game = Table(4);
        var spell = await Creature(game, "Grizzly Bears", "1G");
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island");
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Forest");
        game.Bob.SetLifeTotal(1);
        game.Place(game.Alice, name, ZoneType.Hand);
        game.SetAgent(game.Alice, MakeBot(game.Alice, shipped));

        await game.ResolveAsync();

        Assert.Equal(end, spell.Card.Zone);
        Assert.All(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), land => Assert.True(land.IsTapped));
    }

    // CR 608.2c: the rider comes either way, so only one worth a card is a reason to counter a spell that is simply paid for.
    [Theory]
    [InlineData("Condescend", 1, 0, false)]
    [InlineData("Condescend", 4, 5, false)]
    [InlineData("Condescend", 4, 0, true)]
    [InlineData("Overrule", 2, 0, false)]
    [InlineData("Overrule", 5, 6, false)]
    [InlineData("Overrule", 5, 0, true)]
    [InlineData("Offering to Asha", 4, 6, false)]
    [InlineData("Offering to Asha", 4, 0, true)]
    [InlineData("Stymied Hopes", 2, 3, false)]
    [InlineData("Stymied Hopes", 2, 0, true)]
    [InlineData("Sage's Dousing", 3, 6, false)]
    [InlineData("Sage's Dousing", 3, 6, true, "Prodigal Sorcerer")]
    [InlineData("Runeboggle", 3, 6, true)]
    public async Task ACastingTaxBotSpendsAPayableTaxOnlyForACard(string name, int lands, int payerLands, bool casts,
        string? beside = null)
    {
        foreach (var shipped in new[] { false, true })
        {
            using var game = Table(4);
            await Creature(game, "Grizzly Bears", "1G");
            for (var i = 0; i < lands; i++) game.Place(game.Alice, i == 0 && name is "Overrule" or "Offering to Asha" ? "Tundra" : "Island");
            for (var i = 0; i < payerLands; i++) game.Place(game.Bob, "Forest");
            if (beside is not null) game.Place(game.Alice, beside);
            var tax = game.Place(game.Alice, name, ZoneType.Hand);
            game.SetAgent(game.Alice, MakeBot(game.Alice, shipped));
            game.SetAgent(game.Bob, MakeBot(game.Bob, shipped));

            await game.ResolveAsync();

            Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, tax.Zone);
        }
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 5, false)]
    [InlineData(2, 1, true)]
    public async Task BothBotsCountDelveBeforeCastingLogicKnot(int graveyardCards, int payerLands, bool casts)
    {
        foreach (var shipped in new[] { false, true })
        {
            using var game = Table(4);
            var spell = await Creature(game, "Grizzly Bears", "1G");
            game.Place(game.Alice, "Island");
            game.Place(game.Alice, "Island");
            var delve = Enumerable.Range(0, graveyardCards)
                .Select(_ => game.Place(game.Alice, "Shock", ZoneType.Graveyard)).ToArray();
            for (var i = 0; i < payerLands; i++) game.Place(game.Bob, "Forest");
            var knot = game.Place(game.Alice, "Logic Knot", ZoneType.Hand);
            game.SetAgent(game.Alice, MakeBot(game.Alice, shipped));
            game.SetAgent(game.Bob, MakeBot(game.Bob, shipped));

            await game.ResolveAsync();

            Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, knot.Zone);
            Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Battlefield, spell.Card.Zone);
            Assert.All(delve, card => Assert.Equal(casts ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
        }
    }

    // Three lands are exactly the counter's price. Only the spell's controller is asked to pay (CR 118.12a).
    [Theory]
    [InlineData(false, "Grizzly Bears", "1G", 3, 0, false)]
    [InlineData(true, "Grizzly Bears", "1G", 3, 0, false)]
    [InlineData(false, "Grizzly Bears", "1G", 2, 5, true)]
    [InlineData(true, "Grizzly Bears", "1G", 2, 5, true)]
    [InlineData(false, "Craw Wurm", "4GG", 2, 0, true)]
    [InlineData(true, "Craw Wurm", "4GG", 2, 0, true)]
    public async Task BothBotsCastMetallicRebukeOnlyWhenItsPriceCannotBePaid(
        bool shipped, string target, string mana, int payerLands, int anotherOpponentsLands, bool casts)
    {
        using var game = Table(4);
        var spell = await Creature(game, target, mana);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        for (var i = 0; i < payerLands; i++) game.Place(game.Bob, "Forest");
        for (var i = 0; i < anotherOpponentsLands; i++) game.Place(game.Carol, "Forest");
        var rebuke = game.Place(game.Alice, "Metallic Rebuke", ZoneType.Hand);
        game.SetAgent(game.Alice, MakeBot(game.Alice, shipped));
        game.SetAgent(game.Bob, MakeBot(game.Bob, shipped));

        await game.ResolveAsync();

        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, rebuke.Zone);
        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Battlefield, spell.Card.Zone);
    }

    // CR 702.40a, 118.12a: storm copies the counter for each spell cast before it, and each copy asks for {1} again.
    // Two spells came first here, so the target's controller pays three times or loses the spell. With four lands they
    // pay and keep one, so the counter is held; with three it takes all their mana, and with two they can't pay.
    [Theory]
    [InlineData(false, 4, false, false)]
    [InlineData(true, 4, false, false)]
    [InlineData(false, 3, true, false)]
    [InlineData(true, 3, true, false)]
    [InlineData(false, 2, true, true)]
    [InlineData(true, 2, true, true)]
    public async Task BothBotsCountEveryStormCopyBeforeCastingFlusterstorm(bool shipped, int payerLands, bool casts,
        bool countered)
    {
        using var game = Table(4);
        game.SetTurn(game.Bob);
        await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        await game.ResolveAsync();
        await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Divination", ZoneType.Hand), "2U");
        game.Place(game.Alice, "Island");
        for (var i = 0; i < payerLands; i++) game.Place(game.Bob, "Forest");
        var storm = game.Place(game.Alice, "Flusterstorm", ZoneType.Hand);
        game.SetAgent(game.Alice, MakeBot(game.Alice, shipped));
        game.SetAgent(game.Bob, MakeBot(game.Bob, shipped));

        await game.ResolveAsync();

        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, storm.Zone);
        Assert.Equal(countered ? 10 : 8, game.Bob.Zones.Library.Count);
    }

    private static IPlayerAgent MakeBot(Majik.Core.Players.Player player, bool shipped) =>
        shipped ? new Majik.Bot.BotPlayerAgent(player, new Majik.Bot.BotConfig("Default", Strategy: "heuristic"))
            : new HeuristicBotAgent();

    [Fact]
    public void TheNewBotPolicyAllocatesNothingForAnOrdinarySpell()
    {
        using var game = Table(4);
        var card = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        var policy = new HoldPayableCounter();
        var question = new CastHoldQuestion(game.Context(game.Alice), game.Alice, card, alternative: null);
        var before = Fingerprint();
        var held = false;

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) held |= policy.Holds(ref question);
        }).AtMost(0);

        Assert.False(held);
        Assert.Equal(before, Fingerprint());

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    private static DecisionLog Observe(TestGame game)
    {
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    private static IEnumerable<PaymentOffer> Offers(DecisionLog log) =>
        log.Entries.Select(e => (e.Decision as YesNo)?.Offer).OfType<PaymentOffer>();

    [Theory]
    [InlineData("Counter target spell unless its controller pays {3}. If they do, populate.")]
    [InlineData("Counter target spell unless its controller pays {X}, where X is your devotion to blue. If they do, populate.")]
    [InlineData("Counter target spell unless its controller pays {1} for each card in your graveyard. If they do, populate.")]
    [InlineData("Counter target spell unless its controller pays {2} plus an additional {1} for each Faerie you control. If they do, populate.")]
    [InlineData("Counter target spell unless its controller pays {1}. If that spell is countered this way, exile it instead of putting it into its owner's graveyard. If they do, populate.")]
    public void AnUnknownRiderRefusesTheWholeParagraph(string words)
    {
        var card = new CardEntity { Name = "Payment Fixture", ManaCost = "{X}{U}", TypeLine = "Instant", OracleText = words };
        Assert.Null(new InstructionSpellFamily().Read(card, words));
        Assert.Null(new OrderedStepsSpellFamily().Read(card, words));
    }

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Task<Spell> Creature(TestGame game, string name, string mana)
    {
        game.SetTurn(game.Bob);
        return CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, name, ZoneType.Hand), mana);
    }

    private static async Task Counter(TestGame game, string name, string mana, Spell target, int? x = null)
    {
        var counter = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (x is { } announced) game.Script(game.Alice).QueueX(announced);
        Assert.True(await game.CastAsync(game.Alice, counter, target),
            $"{name}: {string.Join(", ", game.Script(game.Alice).ActionsReversed)}");
    }
}
