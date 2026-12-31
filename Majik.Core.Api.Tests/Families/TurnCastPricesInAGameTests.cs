using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.TestSupport.Blocking;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class TurnCastPricesInAGameTests(ITestOutputHelper output)
{
    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Boulder Salvo", "Surge")]
    public async Task SurgeOpensAfterYourSpellAndClosesOnTheNextTurn()
    {
        // CR 702.117a. The Oath of the Gatewatch ruling counts spells before they resolve.
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(Deck: ["Island", "Island"]));
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Boulder Salvo", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var damage = game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
        game.AddMana(you, "1R");
        Assert.Empty(For("surge"));
        await ScenarioKit.Cast(game, game.Bob, "Opt", "U");
        await game.ResolveAsync();
        Assert.Empty(For("surge"));
        await ScenarioKit.Cast(game, you, "Opt", "U");
        Assert.Equal(1, game.Services.Stack.Count);
        Assert.Empty(For("surge")); // Boulder Salvo still has sorcery timing.
        await game.ResolveAsync();
        game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        Assert.True(await game.ActAsync(you, Assert.Single(For("surge"))));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        var hit = Assert.Single(damage);
        Assert.Same(target, hit.TargetCard);
        Assert.Equal(4, hit.Amount);
        await game.RunTurnAsync(game.Bob);
        game.SetTurn(you, turn: 3);
        game.AddMana(you, "1R");
        game.Place(game.Bob, "Grizzly Bears");
        card = game.Place(you, "Boulder Salvo", ZoneType.Hand);
        Assert.Empty(For("surge"));

        IEnumerable<PriorityAction.CastSpell> For(string id) => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(c => ReferenceEquals(c.Card, card) && c.PermissionOfferId == id);
    }

    [Theory]
    [InlineData(2, "Eagle Vision", "1U", "Royal Assassin", AlternativePriceKeyword.Freerunning, 3)]
    [InlineData(4, "Eagle Vision", "1U", "Woodland Changeling", AlternativePriceKeyword.Freerunning, 3)]
    [InlineData(2, "Thieves' Fortune", "U", "Woodland Changeling", AlternativePriceKeyword.Prowl, 1)]
    [InlineData(4, "Thieves' Fortune", "U", "Woodland Changeling", AlternativePriceKeyword.Prowl, 1)]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Eagle Vision", "Freerunning")]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Thieves' Fortune", "Prowl")]
    public async Task ACombatPriceRemembersTheSourceAfterItLeaves(
        int seats, string name, string mana, string source, AlternativePriceKeyword keyword, int cardsDrawn)
    {
        // CR 702.76a, 702.173a. A Kindred Rogue spell shares a creature type with changeling.
        // Assassin's Creed rulings: the source needs to be an Assassin or commander when it deals combat damage.
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra);
        var you = game.Alice;
        var defender = game.Players[^1];
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Hand);
        Assert.True(game.Services.TurnState.TracksCombatPrices);
        var own = game.Place(you, source);
        var opposing = game.Place(game.Bob, source);
        var wrongType = game.Place(you, "Grizzly Bears");
        game.AddMana(you, mana);
        Assert.Empty(Prices());
        DamageFunnel.Deal(defender, 1, own, events: game.Services.EventBus);
        DamageFunnel.Deal(you, 1, opposing, combat: true, events: game.Services.EventBus);
        DamageFunnel.Deal(defender, 1, wrongType, combat: true, events: game.Services.EventBus);
        Assert.Empty(Prices());

        Assert.Equal(1, DamageFunnel.Deal(defender, 1, own, combat: true, events: game.Services.EventBus));
        Assert.True(game.Services.TurnState.PaidByCombatDamage(you, card, keyword));
        ScenarioKit.Leave(game, own);
        Assert.True(game.Services.TurnState.PaidByCombatDamage(you, card, keyword));
        var fork = GameStateCloner.Clone(game.Players, liveTurnState: game.Services.TurnState);
        var forkTurn = Assert.IsType<Majik.Core.Game.TurnState>(fork.TurnState);
        Assert.True(forkTurn.PaidByCombatDamage(fork.PlayerMap[you], fork.CardMap[card.InstanceId], keyword));
        forkTurn.Reset();
        Assert.False(forkTurn.PaidByCombatDamage(fork.PlayerMap[you], fork.CardMap[card.InstanceId], keyword));
        Assert.True(game.Services.TurnState.PaidByCombatDamage(you, card, keyword));
        game.SetTurn(you, StepStateType.PostCombatMain);
        var context = game.Context();
        var offered = Assert.Single(CastOptions.Candidates(you, context), option => ReferenceEquals(option.Card, card)
            && option.Alternative is PrintedAlternativeCost printed && printed.Spec.Keyword == keyword);
        var inspection = new OfferDryRun(context, game.Services.Effects);
        inspection.Offer(offered, null, out var reason);
        Assert.Null(reason);
        Assert.True(await game.ActAsync(you, Assert.Single(Prices())), string.Join(" ", game.Script(you).ActionsReversed));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(cardsDrawn, you.Zones.Hand.CardsView.Count);

        IEnumerable<PriorityAction.CastSpell> Prices() => OfferedPriorityActions.For(game.Context(), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Where(c => ReferenceEquals(c.Card, card)
                && c.AlternativeCost is PrintedAlternativeCost price && price.Spec.Keyword == keyword);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderOpensFreerunningOnlyWhenDamageGetsThrough(bool fourSeats)
    {
        // CR 702.173a, 615.6. Prevented damage never opens freerunning.
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]);
        var extra = fourSeats ? seat : null;
        using var game = new TestGame(seat, seat, extra, format: GameFormat.Commander, dave: extra);
        var you = game.Alice;
        var foe = game.Players[^1];
        var card = game.Place(you, "Eagle Vision", ZoneType.Hand);
        var commander = game.Place(you, game.CommandersOf(you)[0]);
        var prevent = true;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => prevent && ReferenceEquals(intent.TargetPlayer, foe),
            (intent, _) => intent with { Amount = 0 }));
        game.AddMana(you, "1U");

        Assert.Equal(0, DamageFunnel.Deal(foe, 2, commander, combat: true, bus: game.Services.Replacements));
        Assert.Empty(Offers());
        prevent = false;
        Assert.Equal(2, DamageFunnel.Deal(foe, 2, commander, combat: true, bus: game.Services.Replacements));
        Assert.True(await game.ActAsync(you, Assert.Single(Offers())));
        await game.ResolveAsync();
        Assert.Equal(3, you.Zones.Hand.Count);

        IEnumerable<PriorityAction.CastSpell> Offers() => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, card)
                && cast.PermissionOfferId == "freerunning");
    }

    [Fact]
    public void OneHundredAttackersDealTheSameDamageWithCombatPriceTracking()
    {
        using var game = new TestGame(bob: new TestSeat(Life: 200));
        var turn = game.Services.TurnState;
        var context = game.Context();
        var damage = Enumerable.Range(0, 100).Select(_ => new AssignedCombatDamage(
            (Permanent)game.Place(game.Alice, "Royal Assassin"), game.Bob, 1)).ToArray();
        Assert.False(turn.TracksCombatPrices);
        var without = AllocationMeasurement.MeasureBytes(Deal, Reset).ObservedBytes;
        Assert.Equal(100, game.Bob.LifeTotal);
        var baseline = Fingerprint();

        turn.TrackCombatPrices();
        var with = AllocationMeasurement.MeasureBytes(Deal, Reset).ObservedBytes;
        Assert.Equal(baseline, Fingerprint());
        Assert.True(turn.PaidByCombatDamage(game.Alice, damage[0].Source, AlternativePriceKeyword.Freerunning));
        turn.ReverseDamage(0, damage.Length);
        Assert.False(turn.PaidByCombatDamage(game.Alice, damage[0].Source, AlternativePriceKeyword.Freerunning));
        output.WriteLine($"100 attackers, at equal game fingerprints: {without:N0} bytes without tracking, {with:N0} with tracking.");

        void Reset()
        {
            turn.Reset();
            game.Bob.LifeTotal = 200;
            game.Bob.ResetTurnTrackers();
        }

        void Deal()
        {
            var dealt = DamageFunnel.DealTogetherAsync(damage, context, null, game.Services.EventBus,
                game.Services.Replacements, firstStrike: false, CancellationToken.None);
            Assert.True(dealt.IsCompletedSuccessfully);
            dealt.Sync();
        }

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellStillOnTheStackOpensSurgeUnderAnUnpricedExilePermission(bool fourSeats)
    {
        // CR 118.9a, 702.117a. The permission and surge answer different questions.
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = fourSeats ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra);
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Comparative Analysis", ZoneType.Exile);
        game.AddMana(you, "2U");
        await ScenarioKit.Cast(game, you, "Opt", "U");
        Assert.Empty(Surge());
        var revoke = ExilePlayPermission.Grant(card, you, PermittedCastPrice.WithoutPayingItsManaCost);
        Assert.Empty(Surge());
        revoke();
        ExilePlayPermission.Grant(card, you, PermittedCastPrice.ItsManaCost);
        game.Script(you).OtherTargets = request => request.LegalCandidates.Where(target => ReferenceEquals(target, you)).ToArray();

        Assert.True(await game.ActAsync(you, Assert.Single(Surge())), string.Join(" ", game.Script(you).ActionsReversed));
        Assert.Equal(2, game.Services.Stack.Count);
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(3, you.Zones.Hand.CardsView.Count);

        IEnumerable<PriorityAction.CastSpell> Surge() => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(c => ReferenceEquals(c.Card, card) && c.AlternativeCost is SurgeAlternativeCost);
    }

    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Leonardo, Big Brother", "Sneak")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeonardoCanSneakAfterAnEmptyBlockDeclaration(bool fourSeats)
    {
        // CR 702.190a–b; TMNT release notes: even when no blockers were declared.
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var caster = game.Alice;
        var defender = game.Players[^1];
        game.SetTurn(caster, StepStateType.DeclareAttackers);
        var card = game.Place(caster, "Leonardo, Big Brother", ZoneType.Hand);
        var attacker = (Permanent)game.Place(caster, "Grizzly Bears");
        LiveAttack.Declare(caster, defender, attacker);
        game.AddMana(caster, "W");
        Assert.Empty(Sneak());

        LiveAttack.NoBlocks(caster);
        game.SetTurn(caster, StepStateType.DeclareBlockers);
        Assert.True(await game.ActAsync(caster, Assert.Single(Sneak())));
        Assert.Equal(ZoneType.Hand, attacker.Zone);
        Assert.True(caster.ManaPool.IsEmpty);
        await game.ResolveAsync();

        var leonardo = Assert.IsAssignableFrom<Permanent>(card);
        Assert.Equal(ZoneType.Battlefield, leonardo.Zone);
        Assert.True(leonardo.IsTapped);
        Assert.Same(defender, LiveAttack.DefenderOf(leonardo));

        IEnumerable<PriorityAction.CastSpell> Sneak() => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, card)
                && cast.PermissionOfferId == "sneak");
    }
}
