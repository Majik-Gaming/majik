using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Tests.Simulation;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Xunit.Abstractions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>CR 702.54 — Bloodthirst on the real damage and battlefield entry paths.</summary>
[Trait("Category", "Guard")]
public sealed class BloodthirstReplacementTests(ITestOutputHelper output) : IDisposable
{
    private readonly TestGame _game = new(alice: new(Deck: ["Forest", "Forest"]), carol: new());

    public void Dispose() => _game.Dispose();

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void EntryUsesTheIncomingController(bool damageOwner, int expected)
    {
        var card = _game.Place(_game.Alice, "Bloodrage Vampire", ZoneType.Library);
        var source = _game.Place(_game.Alice, "Grizzly Bears");
        Deal(damageOwner ? _game.Alice : _game.Bob, 3, source);

        Enter(card, _game.Bob).Should().Be(expected);
        card.Controller.Should().BeSameAs(_game.Bob);
    }

    [Theory]
    [InlineData("Bloodrage Vampire", 1)]
    [InlineData("Gorehorn Minotaurs", 2)]
    public void FixedBloodthirstAddsItsPrintedValueOnce(string name, int expected)
    {
        var undamaged = _game.Place(_game.Alice, name, ZoneType.Library);
        Enter(undamaged, _game.Alice).Should().Be(0);

        var source = _game.Place(_game.Bob, "Grizzly Bears");
        Deal(_game.Bob, 2, source, combat: true);
        Deal(_game.Bob, 3, source);
        Enter(_game.Place(_game.Alice, name, ZoneType.Library), _game.Alice).Should().Be(expected);
    }

    [Fact]
    public async Task OnlyDamageBeforeTheSpellEntersCounts()
    {
        var source = _game.Place(_game.Bob, "Grizzly Bears");
        var card = _game.Place(_game.Alice, "Gorehorn Minotaurs", ZoneType.Hand);
        _game.SetTurn(_game.Alice);
        _game.AddMana(_game.Alice, "2RR");

        (await _game.CastAsync(_game.Alice, card)).Should().BeTrue();
        Deal(_game.Bob, 3, source);
        await _game.ResolveAsync();
        Counters(card).Should().Be(2);

        Deal(_game.Bob, 2, source);
        Counters(card).Should().Be(2);
    }

    [Fact]
    public void XTotalsDamageAcrossSourcesSeatsAndCombatFlags()
    {
        var bears = _game.Place(_game.Bob, "Grizzly Bears");
        var other = _game.Place(_game.Alice, "Grizzly Bears");
        Deal(_game.Bob, 2, bears, combat: true);
        Deal(_game.Carol, 3, other);
        Deal(_game.Alice, 8, other);
        _game.Leave(bears, ZoneType.Graveyard);
        _game.Bob.GainLife(5);

        Enter(Bearer(_game.Alice, (int?)null), _game.Alice).Should().Be(5);
        Enter(_game.Place(_game.Alice, "Petrified Wood-Kin", ZoneType.Library), _game.Alice).Should().Be(5);
    }

    [Fact]
    public void DamagePreventionRedirectionLifeLossAndPermanentDamageUseTheFinalEvent()
    {
        var source = _game.Place(_game.Alice, "Grizzly Bears");
        var victim = _game.Place(_game.Bob, "Grizzly Bears");
        var bus = _game.Services.Replacements;
        _game.Bob.LoseLife(1);
        Fx.PayLife(_game.Bob, 2);
        DamageFunnel.Deal(victim, 1, source, bus: bus);
        Deal(_game.Bob, 0, source);
        bus.Register<DamageIntent>(new PreventNextNDamageToAnyTargetShield(3));
        Deal(_game.Bob, 3, source).Should().Be(0);
        bus.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetPlayer == _game.Bob,
            (hit, _) => hit with { TargetPlayer = _game.Alice }, oneShot: true));
        Deal(_game.Bob, 4, source);
        Enter(Bearer(_game.Alice, (int?)null), _game.Alice).Should().Be(0);

        bus.Register<DamageIntent>(new PreventNextNDamageToAnyTargetShield(2));
        Deal(_game.Bob, 5, source).Should().Be(3);
        Enter(Bearer(_game.Alice, (int?)null), _game.Alice).Should().Be(3);
    }

    [Fact]
    public void InfectAndDamageWithNoCardSourceCount()
    {
        var infect = _game.Place(_game.Alice, "Glistener Elf");
        var life = _game.Bob.LifeTotal;
        Deal(_game.Bob, 2, infect);
        _game.Bob.LifeTotal.Should().Be(life);
        _game.Bob.PoisonCounters.Should().Be(2);
        DamageFunnel.Deal(_game.Carol, 3, events: _game.Services.EventBus);
        _game.Services.TurnState.WasDealtDamageBy(_game.Carol, default, combat: false).Should().BeFalse();

        Enter(Bearer(_game.Alice, (int?)null), _game.Alice).Should().Be(5);
    }

    [Fact]
    public void AnIncomingControlReplacementSetsWhoseHistoryCounts()
    {
        var card = _game.Place(_game.Alice, "Bloodrage Vampire", ZoneType.Library);
        _game.Services.Replacements.Register<ZoneMoveIntent>(new IncomingControl(card, _game.Bob));
        Deal(_game.Alice, 3, _game.Place(_game.Carol, "Grizzly Bears"));

        Enter(card, _game.Alice).Should().Be(1);
        card.Controller.Should().BeSameAs(_game.Bob);
        card.ChangeController(_game.Alice);
        Counters(card).Should().Be(1);
    }

    [Fact]
    public void TeamsUseTheOriginalSeatIdentityThroughShufflingAndCopying()
    {
        using var game = new TestGame(carol: new(), dave: new(), seatingSeed: 4,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 11).Add(1, 11).Add(2, 20).Add(3, 20));
        game.Players.Should().NotEqual(game.Game.PlayersAsSetUp);
        var alice = game.Alice;
        var bob = game.Bob;
        var carol = game.Carol;
        var dave = game.Game.PlayersAsSetUp[3];
        var source = game.Place(bob, "Grizzly Bears");
        DamageFunnel.Deal(bob, 3, source);
        DamageFunnel.Deal(alice, 5, source);
        Counters(game.Enter(alice, "Bloodrage Vampire")).Should().Be(0);

        DamageFunnel.Deal(carol, 2, source);
        DamageFunnel.Deal(dave, 4, source);
        ContextOpponents.Of(game.Players, alice).Should().BeEquivalentTo(new[] { carol, dave });
        game.Services.TurnState.DamageDealtToOpponents(alice).Should().Be(6);
        Counters(game.Enter(alice, "Gorehorn Minotaurs")).Should().Be(2);

        using var copy = new GameCopy(game);
        copy.Services.TurnState.DamageDealtToOpponents(copy.Of(alice)).Should().Be(6);
    }

    [Fact]
    public async Task OneShotCounterReplacementAffectsOnlyOneSimultaneousPlacement()
    {
        var first = Bearer(_game.Alice, 2);
        var second = Bearer(_game.Alice, 2);
        Deal(_game.Bob, 2, _game.Place(_game.Alice, "Grizzly Bears"));
        _game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (add, _) => add.Type == CounterType.PlusOnePlusOne, (add, _) => add with { Amount = add.Amount * 2 },
            oneShot: true));

        await _game.Services.Zones.MoveCardsToAsync(
            [new(first, ZoneType.Battlefield, _game.Alice), new(second, ZoneType.Battlefield, _game.Alice)], Context());

        new[] { Counters(first), Counters(second) }.Should().BeEquivalentTo(new[] { 4, 2 });
    }

    [Fact]
    public void ApplyingAPreviewKeepsTheChoiceBetweenBloodthirstAndAnotherReplacement()
    {
        var card = Bearer(_game.Alice, 1, 1);
        Deal(_game.Bob, 2, _game.Place(_game.Alice, "Grizzly Bears"));
        var bus = _game.Services.Replacements;
        bus.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == card && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { EntersTapped = move.PlusOneCountersOnEnter > 0 }));
        var proposed = new ZoneMoveIntent(card, ZoneType.Library, ZoneType.Battlefield, _game.Alice);
        var orders = bus.Orders(proposed);
        var tapped = orders.First(order => order.Result!.EntersTapped);
        orders.Should().Contain(order => !order.Result!.EntersTapped);
        bus.ApplyInOrder(proposed, tapped.Effects)!.EntersTapped.Should().BeTrue();

        bus.OrderChooser = (_, choices) => choices.ToList().FindIndex(label => label.Contains("enters the battlefield tapped"));
        Enter(card, _game.Alice).Should().Be(2);
        card.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Branching Evolution", 6)]
    [InlineData("Solemnity", 0)]
    public async Task CountersCombineBeforeReplacementAndAreVisibleOnEntry(string replacement, int expected)
    {
        var card = _game.Place(_game.Alice, "Gorehorn Minotaurs", ZoneType.Library);
        _game.Place(_game.Alice, replacement);
        Deal(_game.Bob, 2, _game.Place(_game.Alice, "Grizzly Bears"));
        int? observed = null;
        _game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == card && e.ToZone == ZoneType.Battlefield) observed = Counters(card);
        });

        await _game.Services.Zones.MoveCardAsync(card, ZoneType.Library, ZoneType.Battlefield, Context(),
            _game.Alice, entersWith: (CounterType.PlusOnePlusOne, 1));

        observed.Should().Be(expected);
        Counters(card).Should().Be(expected);
        _game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    public async Task CopyEntriesPreserveRepeatedXAndUseTheCopiersOpponents()
    {
        var donor = Bearer(_game.Alice, 2, null, null);
        Deal(_game.Alice, 3, _game.Place(_game.Carol, "Grizzly Bears"));
        Enter(donor, _game.Alice).Should().Be(0);
        CountersService.Add(donor, CounterType.PlusOnePlusOne, 9);
        _game.Services.Effects.Register(AbilityEffects.Gains(donor, GrantedAbility.Keyword("Bloodthirst", 6)));
        _game.Script(_game.Bob).QueueFromPile(_ => donor);

        var metamorph = await _game.EnterAsync(_game.Bob, "Phyrexian Metamorph");
        Counters(metamorph).Should().Be(8);
        var token = TokenFactory.CreateCopies((Permanent)metamorph, _game.Bob).Single();
        Counters(token).Should().Be(8);
        Counters(donor).Should().Be(9);
    }

    // CR 702.54 — a pool card's copy is built as the card, so its marker must be there exactly once.
    [Theory]
    [InlineData("Bloodrage Vampire", 1)]
    [InlineData("Gorehorn Minotaurs", 2)]
    [InlineData("Petrified Wood-Kin", 3)]
    public async Task TokenAndSpellCopiesOfAPoolCardCountOnceForTheirOwnController(string name, int expected)
    {
        var spell = _game.PushSpell(_game.Alice, (Card)_game.Game.CreateCard(_game.Alice, name));
        await SpellCopier.PushCopyAsync(ResolutionContext.For(_game.Bob, null, _game.Context(), null),
            _game.Services.Stack, spell, _game.Bob);
        Deal(_game.Alice, 3, _game.Place(_game.Carol, "Grizzly Bears"));
        await _game.ResolveAsync();

        var original = (Permanent)_game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == name);
        Counters(original).Should().Be(0);
        Counters(_game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == name)).Should().Be(expected);
        Counters(TokenFactory.CreateCopies(original, _game.Alice).Single()).Should().Be(0);
        Counters(TokenFactory.CreateCopies(original, _game.Bob).Single()).Should().Be(expected);
    }

    [Fact]
    public async Task LosingTheAbilityInTheProspectiveViewStopsTheReplacement()
    {
        var card = Bearer(_game.Alice, 1);
        Deal(_game.Bob, 2, _game.Place(_game.Alice, "Grizzly Bears"));
        var source = (Permanent)_game.Place(_game.Bob, "Grizzly Bears");
        _game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source, ObjectFilter.Is(CardType.Creature)));

        await _game.Services.Zones.MoveCardAsync(card, card.Zone, ZoneType.Battlefield, Context(), _game.Alice);
        Counters(card).Should().Be(0);
    }

    [Fact]
    public async Task CopyingAwayThePrintedAbilitiesStopsBloodthirst()
    {
        var donor = (Permanent)_game.Place(_game.Bob, "Grizzly Bears");
        Deal(_game.Bob, 1, donor);
        var card = Bearer(_game.Alice, 1);
        CopyEffects.RegisterCopy(_game.Services.Effects, card, donor, tracking: ObjectTracking.NextBattlefieldObject);
        await _game.Services.Zones.MoveCardAsync(card, card.Zone, ZoneType.Battlefield, Context(), _game.Alice);
        Counters(card).Should().Be(0);

        CopyEffects.RegisterCopy(_game.Services.Effects, donor, (Permanent)_game.Place(_game.Alice, "Bloodrage Vampire"));
        Counters(donor).Should().Be(0, "becoming a copy is not an entry");
    }

    // CR 400.7a, 702.54c — the spell grant that follows counts once, as does every surviving instance.
    [Theory]
    [InlineData(false, 13)]
    [InlineData(true, 11)]
    public async Task IdenticalPrintedInstancesAndSpellAndBattlefieldGrantsApplyIndependently(bool removeGrant, int expected)
    {
        var card = Bearer(_game.Alice, 2, 2, null);
        _game.Services.Effects.Register(AbilityEffects.Gains(card, GrantedAbility.Keyword("Bloodthirst", 6)));
        _game.PushSpell(_game.Alice, card);
        var granting = (Permanent)_game.Place(_game.Alice, "Grizzly Bears");
        _game.Services.Effects.Register(AbilityEffects.Gains(card, GrantedAbility.Keyword("Bloodthirst", 3), untilEndOfTurn: false));
        var grant = AbilityEffects.PermanentsHave(granting, ObjectFilter.YouControl & ObjectFilter.Other,
            GrantedAbility.Keyword("Bloodthirst", 2));
        _game.Services.Effects.Register(grant);
        Deal(_game.Bob, 4, granting);
        if (removeGrant) _game.Leave(granting, ZoneType.Exile);

        await _game.ResolveAsync();
        Counters(card).Should().Be(expected);
    }

    [Fact]
    public async Task AGrantSourceEnteringWithItsRecipientsDoesNotAffectThem()
    {
        var source = (Permanent)_game.Place(_game.Alice, "Grizzly Bears", ZoneType.Library);
        _game.Services.Effects.Register(AbilityEffects.PermanentsHave(source,
            ObjectFilter.YouControl & ObjectFilter.Other, GrantedAbility.Keyword("Bloodthirst", 2)));
        var first = Bearer(_game.Alice, 1);
        var second = Bearer(_game.Alice, 1);
        Deal(_game.Bob, 1, _game.Place(_game.Carol, "Grizzly Bears"));
        await _game.Services.Zones.MoveCardsToAsync(
            [new(source, ZoneType.Battlefield, _game.Alice), new(first, ZoneType.Battlefield, _game.Alice),
                new(second, ZoneType.Battlefield, _game.Alice)], Context());
        Counters(first).Should().Be(1);
        Counters(second).Should().Be(1);

        var later = Bearer(_game.Alice, 1);
        Enter(later, _game.Alice).Should().Be(3);
    }

    [Fact]
    public void DefinitionBuildUsesTheSameStaticMarker()
    {
        const string name = "Bloodthirst definition creature";
        var face = CardDefinition.Creature(name, "{1}", 2, 2).Build().Faces[0].Printed;
        var definition = new CardDefinition(name, Layout.Normal, Seq.Of(new FaceDef(face, Seq.Of<AbilityDef>(
            new AbilityDef.Keyword("Bloodthirst") { Value = 2 }, new AbilityDef.Keyword("Bloodthirst")))));
        var built = (Permanent)DefinitionBuild.Build(definition, _game.Alice);
        built.Abilities.OfType<KeywordAbility>().Select(ability => ability.Description).Should().Equal("Bloodthirst 2", "Bloodthirst X");
        built.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty();
        Deal(_game.Carol, 3, _game.Place(_game.Alice, "Grizzly Bears"));
        Counters(_game.Enter(_game.Alice, built)).Should().Be(5);
    }

    [Fact]
    public async Task AnAbilityStillDealsDamageAfterItsSourceIsSacrificed()
    {
        var source = (Permanent)_game.Place(_game.Alice, "Fanatical Firebrand");
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        _game.SetTurn(_game.Alice);

        (await _game.ActivateAsync(_game.Alice, ability, _game.Carol)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        await _game.ResolveAsync();

        Enter(Bearer(_game.Alice, (int?)null), _game.Alice).Should().Be(1);
    }

    [Fact]
    public async Task CancellingDuringTheCopyChoiceDoesNotSpendAOneUseReplacement()
    {
        var card = _game.Place(_game.Alice, "Phyrexian Metamorph", ZoneType.Library);
        var donor = _game.Place(_game.Alice, "Bloodrage Vampire");
        Deal(_game.Bob, 2, donor);
        var bus = _game.Services.Replacements;
        var tap = new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == card && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { EntersTapped = true }, oneShot: true);
        bus.Register(tap);
        using var cancellation = new CancellationTokenSource();
        _game.Script(_game.Alice).QueueFromPile(_ =>
        {
            cancellation.Cancel();
            return donor;
        });
        Func<Task> move = () => _game.Services.Zones.MoveCardAsync(card, ZoneType.Library, ZoneType.Battlefield,
            Context() with { Ct = cancellation.Token }, _game.Alice).AsTask();
        await move.Should().ThrowAsync<OperationCanceledException>();
        bus.Registered<ZoneMoveIntent>().Should().Contain(tap);
        card.Zone.Should().Be(ZoneType.Library);
        Counters(card).Should().Be(0);

        _game.Script(_game.Alice).QueueFromPile(donor);
        await _game.Services.Zones.MoveCardAsync(card, ZoneType.Library, ZoneType.Battlefield, Context(), _game.Alice);
        bus.Registered<ZoneMoveIntent>().Should().NotContain(tap);
        Counters(card).Should().Be(1);
    }

    [Fact]
    public void BindingReconcilesOccurrencesWhenTheKeywordNameArrayHasNoValues()
    {
        var card = Bearer(_game.Alice, 2);
        var entity = new CardEntity { Keywords = "[\"Bloodthirst\"]", OracleText = "Bloodthirst 2\nBloodthirst X\nBloodthirst 2" };
        KeywordBinder.Bind(card, entity, _game.Alice);
        KeywordBinder.Bind(card, entity, _game.Alice);
        card.Abilities.OfType<KeywordAbility>().Select(k => k.Arg).Should().Equal(2, null, 2);
        Deal(_game.Bob, 3, _game.Place(_game.Alice, "Grizzly Bears"));
        Enter(card, _game.Alice).Should().Be(7);
    }

    [Theory]
    [InlineData("Bloodthirst")]
    [InlineData("Bloodthirst -1")]
    [InlineData("Bloodthirst 2147483648")]
    [InlineData("Bloodthirst {1}")]
    public void TheNameAloneDoesNotBindAnInvalidReading(string line)
    {
        var card = Bearer(_game.Alice);
        KeywordBinder.Bind(card, new CardEntity { Keywords = "[\"Bloodthirst\"]", OracleText = line }, _game.Alice);
        card.Abilities.OfType<KeywordAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task BloodthirstRechecksAfterABlinkAndResetsOnAnExtraTurn()
    {
        var card = Bearer(_game.Alice, (int?)null);
        var source = _game.Place(_game.Alice, "Grizzly Bears");
        Deal(_game.Bob, 2, source);
        _game.Bob.WasDealtDamageThisTurn.Should().BeTrue();
        Enter(card, _game.Alice).Should().Be(2);
        Deal(_game.Bob, 1, source);
        _game.Leave(card, ZoneType.Exile);
        Enter(card, _game.Alice).Should().Be(3);

        // CR 500.7: an extra turn begins with the same reset as any other turn.
        _game.Services.ExtraTurns.EnqueueExtraTurn(_game.Alice);
        var starts = new List<Player>();
        _game.Services.EventBus.Subscribe<TurnStartedEvent>(turn => starts.Add(turn.Player));
        await _game.PlayOnAsync(_game.Alice, turn: 1, lastTurn: 2);
        starts.Should().Equal(_game.Alice);
        _game.Bob.WasDealtDamageThisTurn.Should().BeFalse();
        _game.Leave(card, ZoneType.Exile);
        Enter(card, _game.Alice).Should().Be(0);
    }

    [Fact]
    public async Task ADepartingDefenderStillCountsForThePendingSpell()
    {
        var card = Bearer(_game.Alice, (int?)null);
        _game.PushSpell(_game.Alice, card);
        Deal(_game.Carol, 4, _game.Place(_game.Alice, "Grizzly Bears"));
        var concession = _game.Game.ConcedeWhenNextChecked(_game.Carol);

        await _game.ResolveAsync();
        await concession;
        _game.Carol.HasLost.Should().BeTrue();
        Counters(card).Should().Be(4);
    }

    [Fact]
    public async Task AnEntrantsOwnerCanLeaveWhileTheCopyChoiceIsOpen()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Carol, "Phyrexian Metamorph", ZoneType.Library);
        var donor = (Permanent)game.Place(game.Alice, "Bloodrage Vampire");
        DamageFunnel.Deal(game.Bob, 3, donor);
        game.Script(game.Alice).QueueFromPile(options =>
        {
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            return donor;
        });

        await game.Services.Zones.MoveCardAsync(card, ZoneType.Library, ZoneType.Battlefield,
            ResolutionContext.For(game.Alice, null, game.Context(), null), game.Alice);
        game.Carol.HasLost.Should().BeTrue();
        card.HasLeftTheGame.Should().BeTrue();
        Counters(card).Should().Be(0);
    }

    [Fact]
    public void AFaceDownEntrantHasNoPrintedBloodthirst()
    {
        var card = Bearer(_game.Alice, 2);
        Deal(_game.Bob, 3, _game.Place(_game.Alice, "Grizzly Bears"));
        card.MarkFaceDown();

        Enter(card, _game.Alice).Should().Be(0);
    }

    [Fact]
    public async Task ReversingAnEarlierManaActivationKeepsTheLaterDamageRow()
    {
        var first = _game.Place(_game.Alice, "Grizzly Bears");
        var retained = _game.Place(_game.Alice, "Forest");
        var mana = ManaCost.Parse("{G}");
        // Damage in the resolution of the tap-only ability may be reversed.
        var reversible = new ManaAbility(first, _game.Alice, () =>
        {
            Deal(_game.Bob, 2, first);
            return mana;
        }, printedManaGenerated: mana);
        var irreversible = new ManaAbility(retained, _game.Alice, () =>
        {
            Deal(_game.Bob, 3, retained);
            return mana;
        }, canActivateCheck: null, additionalCostPayer: payer => Fx.PayLife(payer, 1), printedManaGenerated: mana);
        first.AddAbility(reversible);
        retained.AddAbility(irreversible);
        var production = new ProducedMana(_game.Alice);
        var resolver = new ManaPaymentResolver(_game.Services.Effects, _game.Services.EventBus);
        (await production.ActivateAsync(reversible, resolver, _game.Context(), default)).Should().BeTrue();
        (await production.ActivateAsync(irreversible, resolver, _game.Context(), default)).Should().BeTrue();

        production.Reverse().Should().ContainSingle();
        _game.Services.TurnState.WasDealtDamageBy(_game.Bob, first.Ref, combat: false).Should().BeFalse();
        _game.Services.TurnState.WasDealtDamageBy(_game.Bob, retained.Ref, combat: false).Should().BeTrue();
        Enter(Bearer(_game.Alice, (int?)null), _game.Alice).Should().Be(3);
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1000, 100)]
    [InlineData(10, 100, 10)]
    [InlineData(100, 1000, 100)]
    [Trait("Category", "Benchmark")]
    public async Task ScalesWithDamageRowsInstancesAndEntrants(int instances, int rows, int entrants)
    {
        using var game = new TestGame(bob: new(Life: 2000));
        var alice = game.Alice;
        var source = game.Place(alice, "Grizzly Bears");
        for (var row = 0; row < rows; row++) DamageFunnel.Deal(game.Bob, 1, source);

        var cards = new List<Creature>();
        for (var index = 0; index < entrants; index++)
        {
            var card = new Creature("Bloodthirst scale creature", "1", 2, 2);
            for (var ability = 0; ability < instances; ability++)
                card.AddAbility(BloodthirstReplacement.Marker(card, alice, null));
            cards.Add(game.Place(alice, card, ZoneType.Library));
        }
        var unrelated = game.Place(alice, "Grizzly Bears", ZoneType.Library);
        var moves = cards.Select(card => new ZoneMove(card, ZoneType.Battlefield, alice))
            .Append(new ZoneMove(unrelated, ZoneType.Battlefield, alice)).ToArray();
        var context = ResolutionContext.For(alice, null, game.Context(), null);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(15),
            () => game.Services.Zones.MoveCardsToAsync(moves, context).AsTask(),
            elapsed => output.WriteLine($"Instances {instances}, damage rows {rows}, entrants {entrants}. {elapsed.TotalMilliseconds:F2} ms."));

        cards.Should().OnlyContain(card => Counters(card) == rows * instances);
        Counters(unrelated).Should().Be(0);
    }

    private Creature Bearer(Player owner, params int?[] values)
    {
        var card = new Creature("Bloodthirst test creature", "1", 2, 2);
        foreach (var value in values) card.AddAbility(BloodthirstReplacement.Marker(card, owner, value));
        return _game.Place(owner, card, ZoneType.Library);
    }

    private ResolutionContext Context() => ResolutionContext.For(_game.Alice, null, _game.Context(), null);

    private sealed class IncomingControl(ICard card, Player incoming) : IReplacementEffect<ZoneMoveIntent>
    {
        public ReplacementStep Step => ReplacementStep.IncomingControl;
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(ZoneMoveIntent move, IReadOnlyList<object> history) =>
            move.Card == card && move.ToZone == ZoneType.Battlefield;
        public ZoneMoveIntent Replace(ZoneMoveIntent move, IReadOnlyList<object> history) => move with { Controller = incoming };
    }

    private int Enter(ICard card, Player controller)
    {
        _game.Services.Zones.MoveCard(card, card.Zone, ZoneType.Battlefield, controller);
        return Counters(card);
    }

    private static int Counters(ICard card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    private int Deal(Player player, int amount, Card source, bool combat = false) =>
        DamageFunnel.Deal(player, amount, source, combat, _game.Services.Replacements, events: _game.Services.EventBus);
}
