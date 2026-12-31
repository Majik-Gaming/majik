using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReleasedSpellRulesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntwineAddsCountersBeforeProliferatingAndAllowsZeroOrTwoTargets(int seats)
    {
        foreach (var targetCount in new[] { 0, 2 })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            var targets = new[] { (Permanent)game.Place(you, "Grizzly Bears"), (Permanent)game.Place(foe, "Grizzly Bears") };
            foe.AddPoisonCounters(1);
            foe.GainEnergy(1);
            var card = game.Place(you, "Unbounded Potential", ZoneType.Hand);
            game.AddMana(you, "4WW");
            game.Script(you).QueueModes([1, 0]);
            game.Script(you).QueueTargets(targets.Take(targetCount).Cast<object>().ToArray());
            game.Script(you).QueueChoice(choices =>
            {
                Assert.Contains(foe, choices);
                Assert.All(targets.Take(targetCount), target =>
                {
                    Assert.Contains(target, choices);
                    Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
                });
                return choices;
            });
            var entwine = OptionalCastPriceInAGameTests.PaidWay(game, card);

            Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(entwine)));
            var request = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.Equal((0, 2), (request.MinTargets, request.MaxTargets));
            await game.ResolveAsync();

            Assert.All(targets, target => Assert.Equal(targetCount, target.Counters.Count(CounterType.PlusOnePlusOne)));
            Assert.Equal(2, foe.PoisonCounters);
            Assert.Equal(2, foe.EnergyCounters);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BoughtBackScryReturnsOnlyAfterItResolves(int seats)
    {
        foreach (var countered in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            var card = game.Place(you, "Mystic Speculation", ZoneType.Hand);
            var actions = game.Record<KeywordActionEvent>();
            game.AddMana(you, "2U");
            var bought = OptionalCastPriceInAGameTests.PaidWay(game, card);

            Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(bought)));
            Assert.Equal(ZoneType.Stack, card.Zone);
            Assert.True(you.ManaPool.IsEmpty);
            if (countered) await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
            await game.ResolveAsync();

            Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Hand, card.Zone);
            if (countered) Assert.Empty(actions);
            else Assert.Equal(3, Assert.Single(actions, action => action.Action.Equals("scry", StringComparison.OrdinalIgnoreCase)).Amount);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CircularLogicsTaxUsesTheGraveyardAtResolutionWhileItIsStillOnTheStack(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        game.SetTurn(foe);
        await ScenarioKit.Cast(game, foe, "Shock", "R", you);
        var shock = game.Services.Stack.Top!;
        game.AddMana(foe, "1");
        game.Script(foe).QueueYesNo(true);
        var extra = game.Place(you, "Forest");
        var logic = await ScenarioKit.Cast(game, you, "Circular Logic", "2U", shock);
        game.Leave(extra, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Stack, logic.Zone);
        Assert.False(foe.ManaPool.IsEmpty);
        await game.ResolveAsync();

        Assert.Equal(18, you.LifeTotal);
        Assert.True(foe.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Graveyard, logic.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntwinedSecondSightPrivatelyOrdersBothShortLibrariesInPrintedOrder(int seats)
    {
        using var game = Table.New(Variant.Plain, ["Island", "Swamp"], atLeast: seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var own = you.Zones.Library.CardsView.ToArray();
        var theirs = foe.Zones.Library.CardsView.ToArray();
        var log = new DecisionLog();
        log.Attach(game.Game);
        var card = game.Place(you, "Second Sight", ZoneType.Hand);
        game.AddMana(you, "2UU");
        game.Script(you).QueueModes([1, 0]);
        game.Script(you).QueueTargets([foe]);
        game.Script(you).QueueChoice(options => options.Reverse().ToArray());
        game.Script(you).QueueChoice(options => options.Reverse().ToArray());

        var entwine = OptionalCastPriceInAGameTests.PaidWay(game, card);
        Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(entwine)));
        Assert.True(you.ManaPool.IsEmpty);
        Assert.DoesNotContain(you, Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates);
        await game.ResolveAsync();

        var orders = log.Entries.Select(entry => entry.Decision).OfType<ChooseOrder<ICard>>().ToArray();
        Assert.Equal(2, orders.Length);
        Assert.All(orders, order => Assert.Same(you, order.For));
        Assert.Equal(theirs, orders[0].Items);
        Assert.Equal(own, orders[1].Items);
        Assert.Equal(theirs.Reverse(), foe.Zones.Library.CardsView);
        Assert.Equal(own.Reverse(), you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeliverReturnsAStolenPermanentToItsOwnerAndATokenCeasesToExist(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var stolen = ScenarioKit.Steal(game, you, foe, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier], Colors: []),
                foe, game.Services.Zones);
        var row = EmbeddedCardRepository.Shared.GetByName("Stand // Deliver")!;
        var deliver = FaceCast.Printing(row, PrintedLines.Of(row).Single(line => line.Face == "Deliver"));

        foreach (var target in new[] { stolen, token })
        {
            var card = game.Place(you, row.Name, ZoneType.Hand);
            game.AddMana(you, "2U");
            Assert.True(await deliver.CastAsync(game, you, card, target));
            Assert.Equal("Deliver", Assert.Single(CardNames.Of(card)));
            await game.ResolveAsync();
            Assert.Equal(new[] { "Stand", "Deliver" }, CardNames.Of(card));
            Assert.Equal(ZoneType.Graveyard, card.Zone);
        }
        Assert.Contains(stolen, you.Zones.Hand.CardsView);
        Assert.DoesNotContain(stolen, foe.Zones.Hand.CardsView);
        Assert.DoesNotContain(token, foe.Zones.Hand.CardsView);
        Assert.DoesNotContain(token, foe.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MerfolkThatEnteredThisTurnCanPayToReturnTheSpellFromTheGraveyard(int seats)
    {
        // CR 302.6: the cost taps chosen creatures, without using their own tap symbols.
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var school = game.Place(you, "Summon the School", ZoneType.Hand);
        var ability = Assert.Single(school.Abilities.OfType<ActivatedAbility>());
        Assert.DoesNotContain(PriorityLegalActions.Build(game.Context(you)).ActivatableAbilities,
            offer => offer.PermanentInstanceId == school.InstanceId);
        game.AddMana(you, "3W");
        Assert.True(await game.CastAsync(you, school));
        await game.ResolveAsync();
        var merfolk = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToList();
        Assert.Equal(2, merfolk.Count);
        merfolk.Add((Permanent)await game.EnterAsync(you, "Merfolk of the Pearl Trident"));
        Assert.False(await game.ActivateAsync(you, ability));
        merfolk.Add((Permanent)await game.EnterAsync(you, "Merfolk of the Pearl Trident"));
        Assert.All(merfolk, card => Assert.False(card.IsTapped));

        Assert.True(await game.ActivateAsync(you, ability));
        Assert.All(merfolk, card => Assert.True(card.IsTapped));
        Assert.Equal(ZoneType.Graveyard, school.Zone);
        await game.ResolveAsync();
        Assert.Contains(school, you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RandomDiscardIsPaidBeforeTheSpellResolvesAndStaysPaidIfCountered(int seats)
    {
        var outcomes = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 1; seed <= 4; seed++)
        {
            var seat = new TestSeat(Deck: ScenarioKit.Library);
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, dave: extra, seed: seed);
            var (you, foe) = (game.Alice, game.Players[^1]);
            var target = game.Place(foe, "Wall of Stone");
            var spell = game.Place(you, "Acceptable Losses", ZoneType.Hand);
            game.AddMana(you, "3R");
            Assert.False(await game.CastAsync(you, spell, target));
            Assert.Equal(ZoneType.Hand, spell.Zone);
            var fodder = new[] { "Plains", "Swamp", "Forest", "Island" }
                .Select(name => game.Place(you, name, ZoneType.Hand)).ToArray();
            var discards = game.Record<DiscardedEvent>();

            Assert.True(await game.CastAsync(you, spell, target));
            var discarded = Assert.Single(discards);
            Assert.True(discarded.WasCost);
            Assert.Contains(discarded.Card, fodder);
            outcomes.Add(discarded.Card.Name);
            Assert.Equal(ZoneType.Graveyard, discarded.Card.Zone);
            Assert.Equal(ZoneType.Stack, spell.Zone);
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
            await game.ResolveAsync();

            Assert.Equal(0, ((Permanent)target).MarkedDamage);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            Assert.Equal(ZoneType.Graveyard, discarded.Card.Zone);
        }
        Assert.True(outcomes.Count > 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AShieldOfZeroStillDrawsAndAChargedShieldOnlyProtectsItsCaster(int seats)
    {
        foreach (var x in new[] { 0, 3 })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            var draws = game.Record<CardDrawnEvent>();
            game.Script(you).QueueX(x);
            await ScenarioKit.Cast(game, you, "Festival of the Guildpact", x == 0 ? "W" : "3W");
            await game.ResolveAsync();
            Assert.Same(you, Assert.Single(draws).Player);

            await ScenarioKit.Cast(game, you, "Shock", "R", foe);
            await game.ResolveAsync();
            Assert.Equal(18, foe.LifeTotal);
            await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            await game.ResolveAsync();
            Assert.Equal(x == 0 ? 18 : 20, you.LifeTotal);
            await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            await game.ResolveAsync();
            Assert.Equal(x == 0 ? 16 : 19, you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModeWithoutTargetsCannotSaveTheSpellFromAnIllegalChosenTarget(int seats)
    {
        // CR 608.2b, 700.2c: damage alone has no targets; choosing destruction adds the one relevant target.
        foreach (var both in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var opponent = game.Players[^1];
            var witness = (Permanent)game.Place(opponent, "Wall of Stone");
            var land = game.Place(opponent, "Forest");
            game.SetTurn(caster);
            var spell = game.Place(caster, "Avengers Disassembled", ZoneType.Hand);
            game.Script(caster).QueueModes(both ? [1, 0] : [0]);
            if (both) game.Script(caster).QueueTargets([land]);
            game.AddMana(caster, "1RR");

            Assert.True(await game.CastAsync(caster, spell));
            Assert.Equal(both ? 1 : 0, game.Script(caster).TargetRequestsSeen.Count);
            if (both) game.Leave(land, ZoneType.Exile);
            await game.ResolveAsync();

            Assert.Equal(both ? 0 : 3, witness.MarkedDamage);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChoosingTheHumanBeforeTheLandStillSearchesBeforeCreatingTheToken(int seats)
    {
        // CR 608.2c, 700.2d: the choice is two distinct modes and their printed order governs resolution.
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        var basic = game.Place(caster, "Forest", ZoneType.Library);
        game.Script(caster).QueueModes([1, 0]);
        game.Script(caster).QueueLibraryPick(options =>
        {
            Assert.Empty(caster.Zones.Battlefield.CardsView);
            return options.Single(card => ReferenceEquals(card, basic));
        });

        await ScenarioKit.Cast(game, caster, "Return from the Wilds", "2G");
        Assert.Empty(game.Script(caster).TargetRequestsSeen);
        await game.ResolveAsync();

        Assert.True(Assert.IsAssignableFrom<Permanent>(basic).IsTapped);
        Assert.Contains(basic, caster.Zones.Battlefield.CardsView);
        var token = Assert.Single(caster.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.Contains(CardSubtype.Human, CurrentCharacteristics.Subtypes(token));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheChosenOpponentRevealsButDiscardsNothingWhenNoCardMatches(int seats, bool empty)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var (caster, foe) = (game.Alice, game.Players[^1]);
        if (!empty)
        {
            game.Place(foe, "Forest", ZoneType.Hand);
            game.Place(foe, "Lightning Bolt", ZoneType.Hand);
        }
        var hand = foe.Zones.Hand.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var discards = game.Record<DiscardedEvent>();
        game.Script(caster).QueueMode(0);

        await ScenarioKit.Cast(game, caster, "Auntie's Sentence", "1B", foe);
        Assert.DoesNotContain(caster, Assert.Single(game.Script(caster).TargetRequestsSeen).LegalCandidates);
        await game.ResolveAsync();

        Assert.Equal(hand, foe.Zones.Hand.CardsView);
        Assert.Equal(hand, reveals.Where(reveal => reveal.From == ZoneType.Hand).Select(reveal => reveal.Card));
        Assert.Empty(discards);
    }

    [Fact]
    public async Task BrainbiteDrawsNothingIfItsTargetConcedesWhileTheGameContinues()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var (caster, foe) = (game.Alice, game.Players[^1]);
        game.Place(foe, "Island", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();

        var spell = await ScenarioKit.Cast(game, caster, "Brainbite", "2UB", foe);
        game.Game.Leave(foe, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.True(foe.HasLost);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task HarmonizingTheCreatureSearchReducesItsPriceAndAllowsFindingNothing(int seats, bool find)
    {
        // CR 702.180a: the creature pays two of X's three generic mana, and the spell is exiled.
        using var game = Table.New(Variant.Plain, ["Forest"], atLeast: seats);
        var caster = game.Alice;
        var payer = (Permanent)game.Place(caster, "Grizzly Bears");
        var eligible = game.Place(caster, "Wind Drake", ZoneType.Library);
        var tooLarge = game.Place(caster, "Hill Giant", ZoneType.Library); // Mana value X + 1.
        var spell = game.Place(caster, "Nature's Rhythm", ZoneType.Graveyard);
        game.AddMana(caster, "1GGGG");
        game.Script(caster).QueueX(3);
        game.Script(caster).QueueChoice(options => [Assert.Single(options)]);
        game.Script(caster).QueueLibraryPick(options =>
        {
            Assert.Same(eligible, Assert.Single(options));
            return find ? eligible : null;
        });

        var harmonize = new HarmonizeAlternativeCost(ManaCost.Parse("{X}{G}{G}{G}{G}"));
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: harmonize)));
        Assert.True(payer.IsTapped);
        Assert.True(caster.ManaPool.IsEmpty);
        await game.ResolveAsync();

        Assert.Equal(find ? ZoneType.Battlefield : ZoneType.Library, eligible.Zone);
        Assert.Equal(ZoneType.Library, tooLarge.Zone);
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DeliriumChecksFourCardTypesAtResolutionWhileTheSorceryIsOnTheStack(int seats, bool gainFourth)
    {
        using var game = Table.New(Variant.Plain, ["Forest"], atLeast: seats);
        var caster = game.Alice;
        var land = Assert.Single(caster.Zones.Library.CardsView);
        var creature = game.Place(caster, "Grizzly Bears", ZoneType.Library);
        var gate = game.Place(caster, "Golgari Guildgate", ZoneType.Library);
        foreach (var name in new[] { "Forest", "Lightning Bolt", "Glorious Anthem" })
            game.Place(caster, name, ZoneType.Graveyard);
        game.Script(caster).QueueLibraryPick(options =>
        {
            Assert.Equal(gainFourth ? 3 : 1, options.Count);
            Assert.Equal(gainFourth, options.Contains(creature) && options.Contains(gate));
            return gainFourth ? creature : land;
        });

        await ScenarioKit.Cast(game, caster, "Traverse the Ulvenwald", "G");
        if (gainFourth) game.Place(caster, "Sol Ring", ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Contains(gainFourth ? creature : land, caster.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Library, gate.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLibrarySearchFindsEitherABasicOrAGateAndRevealsWhatItFinds(int seats)
    {
        using var game = Table.New(Variant.Plain, [], atLeast: seats);
        var caster = game.Alice;
        var basic = game.Place(caster, "Forest", ZoneType.Library);
        var gate = game.Place(caster, "Golgari Guildgate", ZoneType.Library);
        var nonbasic = game.Place(caster, "Taiga", ZoneType.Library);
        game.Place(caster, "Grizzly Bears", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(caster).QueueLibraryPick(options =>
        {
            Assert.Equal(2, options.Count);
            Assert.Contains(basic, options);
            Assert.Contains(gate, options);
            return gate;
        });

        await ScenarioKit.Cast(game, caster, "Open the Gates", "G");
        await game.ResolveAsync();

        Assert.Same(gate, Assert.Single(reveals, reveal => reveal.From == ZoneType.Library && reveal.Viewers is null).Card);
        Assert.Equal(ZoneType.Hand, gate.Zone);
        Assert.Equal(ZoneType.Library, nonbasic.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DestroyThenSearchStillSearchesForTheControllerOfAnIndestructibleLand(int seats)
    {
        // CR 608.2c, 702.12b: the search is a separate instruction.
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        var opponent = game.Players[^1];
        var land = game.Place(opponent, "Darksteel Citadel");
        var basic = game.Place(opponent, "Forest", ZoneType.Library);
        game.SetTurn(caster);
        game.Script(caster).QueueModes([1]);
        game.Script(opponent).QueueYesNo(true);
        game.Script(opponent).QueueLibraryPick(options => options.Single(card => ReferenceEquals(card, basic)));

        await ScenarioKit.Cast(game, caster, "Avengers Disassembled", "1RR", land);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.True(Assert.IsAssignableFrom<Permanent>(basic).IsTapped);
        Assert.Contains(basic, opponent.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FightRequiresBothCreaturesAndAnExileModeNeedsItsGraveyardTarget(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        game.SetTurn(you);
        var mine = game.Place(you, "Grizzly Bears");
        var theirs = game.Place(foe, "Air Elemental");
        var hits = game.Record<DamageDealtEvent>();
        var denial = game.Place(you, "Decisive Denial", ZoneType.Hand);
        game.AddMana(you, "GU");
        game.Script(you).QueueMode(0);
        game.Script(you).QueueTargets([mine]);
        game.Script(you).QueueTargets([theirs]);
        Assert.True(await game.CastAsync(you, denial));

        // CR 701.14b: losing a fighter stops both damage events.
        game.Leave(mine, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Empty(hits);

        // CR 608.2b: losing the graveyard target stops the subsequent draw.
        var gone = game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(you).QueueMode(2);
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, you, "Glorious Decay", "1G", gone);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(gone, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModalTaxIsOfferedAtResolutionAndOnlyAcceptsANoncreatureTarget(int seats)
    {
        foreach (var name in new[] { "Decisive Denial", "Theorix Charm" })
        foreach (var pay in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            game.SetTurn(foe);
            var creature = await ScenarioKit.Cast(game, foe, "Grizzly Bears", "1G");
            var instant = await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            var target = Assert.IsType<StackSpell>(game.Services.Stack.Top);
            var fight = name == "Decisive Denial";
            game.Script(you).QueueMode(fight ? 1 : 0);
            var tax = fight ? "3" : "2";
            game.AddMana(foe, tax);
            game.Script(foe).QueueYesNo(pay);
            await ScenarioKit.Cast(game, you, name, fight ? "GU" : "UB", target);

            Assert.False(foe.ManaPool.IsEmpty);
            var request = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.Same(target, Assert.Single(request.LegalCandidates));
            Assert.Same(instant, target.Card);
            await game.ResolveAsync();

            Assert.Equal(pay ? 18 : 20, you.LifeTotal);
            Assert.Equal(pay, foe.ManaPool.IsEmpty);
            Assert.Equal(ZoneType.Battlefield, creature.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MillThenDrawFromAShortLibraryMillsEverythingAndTheDrawLosesTheGame(int seats)
    {
        using var game = Table.New(Variant.Plain, ["Island", "Swamp"], atLeast: seats);
        var caster = game.Alice;
        var milled = caster.Zones.Library.CardsView.ToArray();
        var moves = game.Record<CardMovedEvent>();
        game.Script(caster).QueueMode(2);
        await ScenarioKit.Cast(game, caster, "Theorix Charm", "UB");
        await game.ResolveAsync();

        Assert.Equal(milled, moves.Where(move => move is { FromZone: ZoneType.Library, ToZone: ZoneType.Graveyard })
            .Select(move => move.Card));
        Assert.True(caster.HasLost);
    }
}
