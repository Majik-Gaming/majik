using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #6467 — paid tap sources that nothing tells apart are searched as a group:
/// the state holds how many of them are tapped, not which (CR 601.2g,
/// 605.3a). States are asserted, never time (#5435). The offer and cast are in
/// PaidFilterGroupInAGameTests (Majik.Core.Api.Tests).
/// </summary>
public sealed class ManaPaymentGroupedSourceTests(ITestOutputHelper output)
{
    private static List<Permanent> Place(TestGame game, string name, int count = 1) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, name)).ToList();

    private (SourceChoice? Payment, long States) Select(TestGame game, string cost)
    {
        ManaPaymentResolver.ResetSearchStates();
        var paid = new ManaPaymentResolver(game.Services.Effects)
            .TryAutoSelectSources(game.Alice, ManaCost.Parse(cost), out var payment);
        output.WriteLine($"{cost}: {paid}, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered, {ManaPaymentResolver.SearchStatesTotal} states");
        return (paid ? payment : null, ManaPaymentResolver.OrderedSearchStatesTotal);
    }

    // CR 106.3, 601.2g: nothing the search asks reads which mana is from a
    // Treasure, so equal sources with and without the subtype stay one group.
    [Fact]
    public void SourcesWhoseManaDiffersOnlyInBeingFromATreasureStayGrouped()
    {
        using var plain = new TestGame();
        using var mixed = new TestGame();
        foreach (var game in new[] { plain, mixed }) Place(game, "Forest", 4);
        Place(plain, "Gruul Signet", 4);
        var signets = Place(mixed, "Gruul Signet", 4);
        foreach (var signet in signets.Skip(2)) mixed.Services.Effects.Register(TypeEffects.AddSubtype(signet, CardSubtype.Treasure));
        signets.Count(signet => ManaUnit.IsTreasureSource(signet)).Should().Be(2);

        foreach (var cost in new[] { "{2}{R}{R}", "{R}{R}{R}{R}{G}{G}{G}{G}" })
        {
            var (same, states) = Select(plain, cost);
            var (payment, marked) = Select(mixed, cost);
            marked.Should().BePositive().And.Be(states, cost);
            (payment is null).Should().Be(same is null, cost);
        }
    }

    private static string Coloured(char symbol, int count) => string.Concat(Enumerable.Repeat($"{{{symbol}}}", count));

    [Fact]
    public void AnUnrelatedTypeEffectKeepsAnUnaffordableVergePaymentGrouped()
    {
        using var game = new TestGame();
        Place(game, "Hushwood Verge");
        Place(game, "Forest").Single().Tap();
        Place(game, "Mountain", 8);
        Place(game, "Prismite");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(
            bears, ObjectFilter.Is(CardType.Creature) & ObjectFilter.Tapped, CardSubtype.Elf));

        // Only the Verge can make green or white outright. Using Prismite
        // for the other color leaves too little mana to pay the generic cost.
        var (payment, _) = Select(game, "{7}{G}{W}");
        payment.Should().BeNull();
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(2_000);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    public void APlaneswalkerAnimationLeavesIndependentForestPaymentsGrouped(int forests)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var kaito = Place(game, "Kaito, Bane of Nightmares").Single();
        CountersService.Add(kaito, CounterType.Loyalty);
        kaito.IsEffectivelyCreature().Should().BeTrue();
        var verge = Place(game, "Hushwood Verge").Single();
        var lands = Place(game, "Forest", forests);

        var (payment, _) = Select(game, $"{{{forests}}}{{W}}");
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(30 * forests);
    }

    [Theory]
    [InlineData("control", 6)]
    [InlineData("control", 8)]
    [InlineData("control", 10)]
    [InlineData("control", 12)]
    [InlineData("types", 6)]
    [InlineData("types", 8)]
    [InlineData("types", 10)]
    [InlineData("types", 12)]
    [InlineData("dryad", 6)]
    [InlineData("dryad", 8)]
    [InlineData("dryad", 10)]
    [InlineData("dryad", 12)]
    [InlineData("yavimaya", 6)]
    [InlineData("yavimaya", 8)]
    [InlineData("yavimaya", 10)]
    [InlineData("yavimaya", 12)]
    public void UnrelatedCharacteristicChangesLeaveIndependentForestPaymentsGrouped(string effect, int forests)
    {
        using var game = new TestGame();
        var verge = Place(game, "Hushwood Verge").Single();
        var lands = Place(game, "Forest", forests);
        if (effect == "control")
        {
            var sower = game.Place(game.Bob, "Sower of Temptation");
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(bears, game.Bob, sower));
            bears.Controller.Should().BeSameAs(game.Bob);
        }
        else if (effect == "types")
        {
            var island = (Permanent)game.Place(game.Bob, "Island");
            island.Tap();
            game.Services.Effects.Register(TypeEffects.AddSubtype(island, CardSubtype.Swamp));
            CurrentCharacteristics.HasSubtype(island, CardSubtype.Swamp).Should().BeTrue();
        }
        else
        {
            GiveOpponentLandGrant(game, dryad: effect == "dryad");
            CurrentCharacteristics.HasSubtype(verge, CardSubtype.Plains).Should().BeFalse();
        }

        var (payment, _) = Select(game, $"{{{forests}}}{{W}}");
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(15 * forests);
    }

    [Theory]
    [InlineData(true, 6)]
    [InlineData(true, 8)]
    [InlineData(true, 10)]
    [InlineData(true, 12)]
    [InlineData(false, 6)]
    [InlineData(false, 8)]
    [InlineData(false, 10)]
    [InlineData(false, 12)]
    public void ACounterPaymentBesideALandGrantLeavesForestPaymentsGrouped(bool dryad, int forests)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var verge = Place(game, "Hushwood Verge").Single();
        GiveOpponentLandGrant(game, dryad);
        var lands = Place(game, "Forest", forests);
        var wall = Place(game, "Wall of Roots").Single();

        var (payment, _) = Select(game, $"{{{forests + 1}}}{{W}}");

        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge).Append(wall));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(20 * forests);
        wall.Counters.Count(CounterType.MinusZeroMinusOne).Should().Be(0);
        lands.Should().OnlyContain(land => !land.IsTapped);
    }

    [Theory]
    [InlineData("Gemstone Mine", true, 6)]
    [InlineData("Gemstone Mine", true, 8)]
    [InlineData("Gemstone Mine", true, 10)]
    [InlineData("Gemstone Mine", true, 12)]
    [InlineData("Gemstone Mine", false, 6)]
    [InlineData("Gemstone Mine", false, 8)]
    [InlineData("Gemstone Mine", false, 10)]
    [InlineData("Gemstone Mine", false, 12)]
    [InlineData("Eldrazi Spawn", true, 6)]
    [InlineData("Eldrazi Spawn", true, 8)]
    [InlineData("Eldrazi Spawn", true, 10)]
    [InlineData("Eldrazi Spawn", true, 12)]
    [InlineData("Eldrazi Spawn", false, 6)]
    [InlineData("Eldrazi Spawn", false, 8)]
    [InlineData("Eldrazi Spawn", false, 10)]
    [InlineData("Eldrazi Spawn", false, 12)]
    [InlineData("Treasure", true, 6)]
    [InlineData("Treasure", true, 8)]
    [InlineData("Treasure", true, 10)]
    [InlineData("Treasure", false, 6)]
    [InlineData("Treasure", false, 8)]
    [InlineData("Treasure", false, 10)]
    public async Task AResourcePaymentBesideALandGrantLeavesForestPaymentsGrouped(string name, bool dryad, int forests)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var verge = Place(game, "Hushwood Verge").Single();
        GiveOpponentLandGrant(game, dryad);
        var lands = Place(game, "Forest", forests);
        var last = name switch
        {
            "Eldrazi Spawn" => TokenFactory.CreateEldraziSpawn(you, game.Services.Zones),
            "Treasure" => TokenFactory.CreateTreasure(you, game.Services.Zones),
            _ => (Permanent)await game.EnterAsync(you, name),
        };
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        ManaPaymentResolver.ResetSearchStates();

        IEnumerable<object>? sources;
        if (name == "Gemstone Mine")
        {
            last.Counters.Count(CounterType.Mining).Should().Be(3);
            resolver.TryAutoSelectSources(you, ManaCost.Parse($"{{{forests}}}{{B}}{{W}}"), out var payment).Should().BeTrue();
            sources = payment.Steps!.Select(step => step.Source);
        }
        else sources = resolver.SelectSourcesAllowing(you, ManaCost.Parse($"{{{forests + 1}}}{{W}}"), BotManaPolicy.MadeToBeSpent);

        sources.Should().BeEquivalentTo(lands.Append(verge).Append(last));
        output.WriteLine($"{name}, {(dryad ? "Dryad" : "Yavimaya")}, {forests}: " +
            $"{ManaPaymentResolver.OrderedSearchStatesTotal} ordered, {ManaPaymentResolver.SearchStatesTotal} total");
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(30 * forests);
        last.Zone.Should().Be(ZoneType.Battlefield);
        lands.Should().OnlyContain(land => !land.IsTapped);
        you.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, 6)]
    [InlineData(true, 8)]
    [InlineData(true, 10)]
    [InlineData(true, 12)]
    [InlineData(false, 6)]
    [InlineData(false, 8)]
    [InlineData(false, 10)]
    [InlineData(false, 12)]
    public async Task ALastMiningCounterBesideALandGrantLeavesIndependentForestPaymentsGrouped(bool dryad, int forests)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var verge = Place(game, "Hushwood Verge").Single();
        GiveOpponentLandGrant(game, dryad);
        var lands = Place(game, "Forest", forests);
        var mine = (Permanent)await game.EnterAsync(you, "Gemstone Mine");
        CountersService.Remove(mine, CounterType.Mining, 2);

        var (payment, _) = Select(game, $"{{{forests}}}{{B}}{{W}}");

        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge).Append(mine));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(30 * forests);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        mine.Counters.Count(CounterType.Mining).Should().Be(1);
        var request = TestPayments.Request(you, $"{{{forests}}}{{B}}{{W}}");
        var named = request.PlanFrom(lands.Cast<ICard>().Append(verge).Append(mine).ToArray());
        (await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid.Should().BeTrue();
        mine.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("attached", 6)]
    [InlineData("attached", 8)]
    [InlineData("attached", 10)]
    [InlineData("attached", 12)]
    [InlineData("Kaito", 6)]
    [InlineData("Kaito", 8)]
    [InlineData("Kaito", 10)]
    [InlineData("Kaito", 12)]
    [InlineData("Pack Leader", 6)]
    [InlineData("Pack Leader", 8)]
    [InlineData("Pack Leader", 10)]
    [InlineData("Pack Leader", 12)]
    public async Task StableSubtypeReadsLeaveIndependentForestPaymentsGrouped(string position, int forests)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var source = Place(game, position == "attached" ? "Hushwood Verge" : "Mox Jasper").Single();
        if (position == "attached")
        {
            await AttachSeasClaim(game);
        }
        else
        {
            game.Place(you, "Shivan Dragon");
            if (position == "Kaito")
            {
                var kaito = Place(game, "Kaito, Bane of Nightmares").Single();
                CountersService.Add(kaito, CounterType.Loyalty);
                kaito.IsEffectivelyCreature().Should().BeTrue();
            }
            else
            {
                var wolf = Place(game, "Werewolf Pack Leader").Single();
                game.AddMana(you, "{3}{G}");
                (await game.ActivateAsync(you, wolf.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
                await game.ResolveAsync();
                CurrentCharacteristics.HasSubtype(wolf, CardSubtype.Human).Should().BeFalse();
                you.ManaPool.IsEmpty.Should().BeTrue();
            }
        }
        var lands = Place(game, "Forest", forests);
        var cost = $"{{{forests}}}{{W}}";
        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        var selected = payment!.Steps!.Select(step => step.Source).ToArray();
        selected.Should().BeEquivalentTo(lands.Append(source));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(16 * forests);

        if (forests != 6) return;
        using (ManaPaymentResolver.WithoutGrouping())
        using (ManaPaymentResolver.WithoutPlainPhase())
        {
            var ungrouped = Select(game, cost).Payment;
            ungrouped.Should().NotBeNull();
            ungrouped!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(selected);
        }
        var request = TestPayments.Request(you, cost);
        var named = request.PlanFrom(lands.Cast<ICard>().Append(source).ToArray());
        (await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Wall of Roots", 6)]
    [InlineData("Wall of Roots", 8)]
    [InlineData("Wall of Roots", 10)]
    [InlineData("Wall of Roots", 12)]
    [InlineData("Gemstone Mine", 6)]
    [InlineData("Gemstone Mine", 8)]
    [InlineData("Gemstone Mine", 10)]
    [InlineData("Gemstone Mine", 12)]
    public async Task AnAttachedTypeWriterAndACounterCostLeaveIndependentForestPaymentsGrouped(string counted, int forests)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var lands = Place(game, "Forest", forests);
        var counterSource = (Permanent)await game.EnterAsync(you, counted);
        var cost = counted == "Gemstone Mine" ? $"{{{forests}}}{{B}}{{W}}" : $"{{{forests + 1}}}{{W}}";

        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge).Append(counterSource));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(30 * forests);

        if (forests != 6) return;
        using (ManaPaymentResolver.WithoutGrouping())
        using (ManaPaymentResolver.WithoutPlainPhase())
        {
            var ungrouped = Select(game, cost).Payment;
            ungrouped.Should().NotBeNull();
            ungrouped!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge).Append(counterSource));
        }
        var request = TestPayments.Request(you, cost);
        var named = request.PlanFrom(lands.Cast<ICard>().Append(verge).Append(counterSource).ToArray());
        (await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid.Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(6, false, true)]
    [InlineData(8, false, true)]
    [InlineData(10, false, true)]
    [InlineData(12, false, true)]
    [InlineData(6, true, true)]
    [InlineData(8, true, true)]
    [InlineData(10, true, true)]
    [InlineData(12, true, true)]
    [InlineData(12, false, false)]
    [InlineData(12, true, false)]
    public async Task AnOpposingManaAddedTriggerLeavesIndependentForestPaymentsGrouped(int forests, bool wall, bool attached)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var verge = Place(game, "Hushwood Verge").Single();
        if (attached) await AttachSeasClaim(game);
        game.SetTurn(game.Bob);
        var sun = (Card)await game.EnterAsync(game.Bob, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Blue);
        game.Services.Triggers.HasManaAdded.Should().BeTrue();
        game.SetTurn(you);
        var sources = Place(game, "Forest", forests);
        sources.Add(verge);
        if (wall) sources.Add(Place(game, "Wall of Roots").Single());
        var cost = $"{{{forests + (wall ? 1 : 0)}}}{{W}}";

        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(sources);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo((wall ? 30 : 16) * forests);

        if (forests != 6) return;
        var request = TestPayments.Request(you, cost);
        var named = request.PlanFrom(sources.Cast<ICard>().ToArray());
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo(sources.Select(source => source.Ref));
        you.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReachableManaAddedTriggerPaysWithItsOwnManaUnit(bool stolen)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(stolen ? game.Bob : you, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        if (stolen) game.Services.Effects.Register(ControlEffects.Gain(sun, you));
        var forest = Place(game, "Forest").Single();
        sun.Controller.Should().BeSameAs(you);

        const string cost = "{G}{G}{W}";
        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo([verge, forest]);
        var request = TestPayments.Request(you, cost);
        request.Proposal.Should().NotBeNull();
        var receipt = await Payment.ExecuteAsync(request.Cost, request.Proposal!, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo([verge.Ref, forest.Ref, sun.Ref]);
        receipt.Spent.Should().ContainSingle(unit => unit.Source == sun.Ref && unit.Color == ManaColor.Green);
        you.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    public static TheoryData<int, ManaColor, string?, bool> FixedManaTriggerCases()
    {
        var cases = new TheoryData<int, ManaColor, string?, bool>();
        foreach (var forests in new[] { 6, 8, 10, 12 })
        foreach (var color in new[] { ManaColor.Blue, ManaColor.White, ManaColor.Green })
        {
            cases.Add(forests, color, null, false);
            cases.Add(forests, color, "Wall of Roots", false);
        }
        cases.Add(6, ManaColor.Green, "Wall of Roots", true);
        cases.Add(12, ManaColor.Green, "Wall of Roots", true);
        cases.Add(6, ManaColor.Green, "Gemstone Mine", false);
        cases.Add(12, ManaColor.Green, "Gemstone Mine", true);
        return cases;
    }

    [Theory]
    [MemberData(nameof(FixedManaTriggerCases))]
    public async Task FixedManaAddedBonusesLeaveEquivalentLandPaymentsGrouped(
        int forests, ManaColor color, string? pricedSource, bool stolen)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer);
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(stolen ? game.Bob : payer, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(color);
        if (stolen) game.Services.Effects.Register(ControlEffects.Gain(sun, payer));
        sun.Controller.Should().BeSameAs(payer);
        var sources = Place(game, "Forest", forests);
        sources.Insert(0, verge);
        Permanent? mine = null;
        if (pricedSource is not null)
        {
            var priced = (Permanent)await game.EnterAsync(payer, pricedSource);
            sources.Add(priced);
            if (pricedSource == "Gemstone Mine")
            {
                mine = priced;
                CountersService.Remove(mine, CounterType.Mining, 2);
            }
        }
        var generic = forests * (color == ManaColor.Green ? 2 : 1) + (pricedSource == "Wall of Roots" ? 1 : 0);
        var cost = $"{{{generic}}}{{W}}" + (color == ManaColor.White ? "{W}" : "") + (mine is null ? "" : "{B}");

        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(sources);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo((pricedSource is null ? 16 : 32) * forests);

        using (ManaPaymentResolver.WithoutPlainPhase())
        {
            var ordered = Select(game, cost).Payment;
            ordered.Should().NotBeNull();
            ordered!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(sources);
            ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(32 * forests);
            if (forests == 6)
            {
                using var grouping = ManaPaymentResolver.WithoutGrouping();
                var individual = Select(game, cost).Payment;
                individual.Should().NotBeNull();
                individual!.Steps!.Select(step => step.Source).Should().Equal(ordered.Steps!.Select(step => step.Source));
            }
        }

        if (forests != 6) return;
        var request = TestPayments.Request(payer, cost);
        var named = request.PlanFrom(sources.Cast<ICard>().ToArray());
        var producers = sources.Select(source => source.Ref).ToArray();
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        var bonus = color == ManaColor.Green ? forests : color == ManaColor.White ? 1 : 0;
        receipt.Spent.Select(unit => unit.Source)
            .Should().BeEquivalentTo(producers.Concat(Enumerable.Repeat(sun.Ref, bonus)));
        payer.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
        if (mine is not null) mine.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARedirectedTapChainKeepsEachPlayersManaAndItsSources(bool recipientIsPayer)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var recipient = recipientIsPayer ? payer : game.Bob;
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(recipient, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        var bridge = (Permanent)game.Place(game.Bob, "Island");
        var forest = Place(game, "Forest").Single();
        game.Services.Triggers.RegisterTriggeredAbility(new TappedForManaAbility(bridge, game.Bob,
            (_, production) => ReferenceEquals(production.Source, forest), (_, _) => [ManaCost.Parse("G")],
            recipient: (_, _) => recipient));

        ManaPaymentState.TypePaymentOrder(payer, new HashSet<ICard>(), null).Should().Be(TapOrder.Distinct);
        var request = TestPayments.Request(payer, recipientIsPayer ? "GGGGW" : "GW");
        request.Proposal.Should().NotBeNull();
        var receipt = await Payment.ExecuteAsync(request.Cost, request.Proposal!, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        payer.ManaPool.IsEmpty.Should().BeTrue();
        var spent = receipt.Spent.Select(unit => unit.Source);
        if (recipientIsPayer)
        {
            spent.Should().BeEquivalentTo([verge.Ref, forest.Ref, bridge.Ref, sun.Ref, sun.Ref]);
            game.Bob.ManaPool.IsEmpty.Should().BeTrue();
        }
        else
        {
            spent.Should().BeEquivalentTo([verge.Ref, forest.Ref]);
            game.Bob.ManaPool.Units.Select(unit => unit.Source).Should().BeEquivalentTo([bridge.Ref, sun.Ref]);
        }
    }

    [Fact]
    public async Task IdenticalOrderedTapsKeepTheSameWitnessAndUnspentBonus()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(payer, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        var forests = Place(game, "Forest", 2);
        const string cost = "GW";
        using var ordered = ManaPaymentResolver.WithoutPlainPhase();
        var (grouped, _) = Select(game, cost);
        grouped.Should().NotBeNull();
        var selected = grouped!.Steps!.Select(step => (ICard)step.Source).ToArray();
        selected.Should().HaveCount(2).And.Contain(verge);
        var usedForest = Assert.Single(forests, forest => selected.Contains(forest));
        using (ManaPaymentResolver.WithoutGrouping())
        {
            var (individual, _) = Select(game, cost);
            individual.Should().NotBeNull();
            individual!.Steps!.Select(step => step.Source).Should().Equal(selected);
        }

        var request = TestPayments.Request(payer, cost);
        var named = request.PlanFrom(selected);
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        var paid = Assert.Single(receipt.Spent, unit => unit.Color == ManaColor.Green);
        var floating = Assert.Single(payer.ManaPool.Units);
        floating.Color.Should().Be(ManaColor.Green);
        new[] { paid.Source, floating.Source }.Should().BeEquivalentTo([usedForest.Ref, sun.Ref]);
        Assert.Single(forests, forest => !ReferenceEquals(forest, usedForest)).IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task PossibleDepartureDoesNotProveTheManaTriggerOrItsControllerFixed()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var sun = (Permanent)await game.EnterAsync(you, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        ManaPaymentState.TypePaymentOrder(you, new HashSet<ICard> { sun }, null).Should().Be(TapOrder.Distinct);

        var keeper = game.Place(you, "Sower of Temptation");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(sun, game.Bob, keeper));
        sun.Controller.Should().BeSameAs(game.Bob);
        ManaPaymentState.TypePaymentOrder(you, new HashSet<ICard> { keeper }, null).Should().Be(TapOrder.Distinct);
    }

    [Fact]
    public async Task OrderedGroupsDistinguishSeparateBonusProducers()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer);
        var drum = Place(game, "Springleaf Drum").Single();
        var forests = Place(game, "Forest", 2);
        var bonuses = new List<Permanent>();
        foreach (var forest in forests)
        {
            var aura = (Permanent)game.Enter(payer, "Overgrowth");
            aura.AttachTo(forest);
            bonuses.Add(aura);
        }
        var wall = Place(game, "Wall of Roots").Single();

        const string cost = "{7}{W}";
        using var ordered = ManaPaymentResolver.WithoutPlainPhase();
        var (choice, states) = Select(game, cost);
        choice.Should().NotBeNull();
        states.Should().BeGreaterThan(0, "the Drum must tap a creature to make white");
        using (ManaPaymentResolver.WithoutGrouping())
        {
            var (individual, individualStates) = Select(game, cost);
            individual.Should().NotBeNull();
            states.Should().Be(individualStates, "the two Aura refs distinguish the Forest activations");
        }

        var request = TestPayments.Request(payer, cost);
        var named = request.PlanFrom(forests.Cast<ICard>().Append(drum).Append(wall).ToArray());
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should()
            .BeEquivalentTo(forests.Select(forest => forest.Ref).Append(drum.Ref).Append(wall.Ref)
                .Concat(bonuses.SelectMany(aura => Enumerable.Repeat(aura.Ref, 2))));
    }

    public static TheoryData<int, string, ManaColor, bool> OpposingTapListeners()
    {
        var cases = new TheoryData<int, string, ManaColor, bool>();
        foreach (var forests in new[] { 6, 8, 10, 12 })
        foreach (var wall in new[] { false, true })
        {
            cases.Add(forests, "Mirari's Wake", ManaColor.Green, wall);
            cases.Add(forests, "Overgrowth", ManaColor.Green, wall);
            cases.Add(forests, "Overgrowth", ManaColor.Blue, wall);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(OpposingTapListeners))]
    public async Task OpposingTapListenerKeepsEquivalentForestsGrouped(
        int forests, string listener, ManaColor color, bool wall)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var verge = Place(game, "Hushwood Verge").Single();
        var mountain = await AttachSeasClaim(game);
        var source = (Permanent)game.Enter(game.Bob, listener);
        if (listener == "Overgrowth") source.AttachTo(mountain);
        var sun = (Permanent)await game.EnterAsync(payer, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(color);
        var sources = Place(game, "Forest", forests);
        sources.Insert(0, verge);
        if (wall) sources.Add((Permanent)await game.EnterAsync(payer, "Wall of Roots"));
        var generic = forests * (color == ManaColor.Green ? 2 : 1) + (wall ? 1 : 0);
        var cost = $"{{{generic}}}{{W}}";
        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(sources);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo((wall ? 32 : 16) * forests);

        if (forests != 6) return;
        var request = TestPayments.Request(payer, cost);
        var named = request.PlanFrom(sources.Cast<ICard>().ToArray());
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo(sources.Select(s => s.Ref)
            .Concat(Enumerable.Repeat(sun.Ref, color == ManaColor.Green ? forests : 0)));
        payer.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    public static TheoryData<int, ManaColor, string> FixedAndUnreachableTapListeners()
    {
        var cases = new TheoryData<int, ManaColor, string>();
        foreach (var forests in new[] { 6, 8, 10, 12 })
        foreach (var color in new[] { ManaColor.Green, ManaColor.Blue })
        foreach (var scenario in new[] { "tapped enchanted land", "own Wake", "stolen Wake", "given Wake",
                     "opposing Aura on own Forest", "Cub", "Roxanne", "creature suppression", "suppression with Wake" })
            cases.Add(forests, color, scenario);
        return cases;
    }

    [Theory]
    [MemberData(nameof(FixedAndUnreachableTapListeners))]
    public async Task FixedAndUnreachableTapListenersKeepEquivalentForestsGrouped(
        int forests, ManaColor color, string scenario)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(payer, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(color);
        var lands = Place(game, "Forest", forests);
        var spent = lands.Select(land => land.Ref).Append(verge.Ref).ToList();
        if (color == ManaColor.Green) spent.AddRange(Enumerable.Repeat(sun.Ref, forests));

        switch (scenario)
        {
            case "tapped enchanted land":
                var mountain = Place(game, "Mountain").Single();
                mountain.Tap();
                ((Permanent)game.Enter(payer, "Overgrowth")).AttachTo(mountain);
                break;
            case "creature suppression":
                game.Place(game.Bob, "Dress Down");
                break;
            case "suppression with Wake":
                game.Place(game.Bob, "Dress Down");
                goto case "own Wake";
            case "own Wake":
            case "stolen Wake":
            case "given Wake":
                var wake = (Permanent)game.Enter(scenario == "stolen Wake" ? game.Bob : payer, "Mirari's Wake");
                if (scenario is "stolen Wake" or "given Wake")
                    game.Services.Effects.Register(ControlEffects.Gain(wake, scenario == "stolen Wake" ? payer : game.Bob));
                if (scenario != "given Wake") spent.AddRange(Enumerable.Repeat(wake.Ref, forests + 1));
                break;
            case "opposing Aura on own Forest":
                var aura = (Permanent)game.Enter(game.Bob, "Overgrowth");
                aura.AttachTo(lands[0]);
                spent.AddRange(Enumerable.Repeat(aura.Ref, 2));
                break;
            case "Cub":
                Place(game, "Badgermole Cub");
                break;
            case "Roxanne":
                Place(game, "Roxanne, Starfall Savant");
                break;
        }

        var cost = $"{{{spent.Count - 1}}}{{W}}";
        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands.Append(verge));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(16 * forests);

        if (forests != 6) return;
        var request = TestPayments.Request(payer, cost);
        var named = request.PlanFrom(lands.Cast<ICard>().Prepend(verge).ToArray());
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo(spent);
        payer.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }


    [Theory]
    [InlineData(6, true)]
    [InlineData(6, false)]
    [InlineData(12, true)]
    [InlineData(12, false)]
    public async Task DamageRiderKeepsEquivalentForestsGrouped(int forests, bool ownSun)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(ownSun ? payer : game.Bob, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        game.Enter(game.Bob, (Enchantment)NamedCardFactory.Create("Overabundance", game.Bob));
        var lands = Place(game, "Forest", forests);
        var cost = $"{{{forests * (ownSun ? 3 : 2) + 1}}}{{W}}";
        var (payment, _) = Select(game, cost);
        payment!.Steps!.Select(a => a.Source).Should().BeEquivalentTo(lands.Append(verge));
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(16 * forests);
        if (forests != 6) return;
        using (ManaPaymentResolver.WithoutGrouping())
        {
            var (individual, _) = Select(game, cost);
            individual!.Steps!.Select(a => a.Source).Should().Equal(payment.Steps!.Select(a => a.Source));
        }
        var life = payer.LifeTotal;
        var request = TestPayments.Request(payer, cost);
        var receipt = await Payment.ExecuteAsync(request.Cost, request.Proposal!, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        payer.LifeTotal.Should().Be(life - forests - 1);
        payer.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpaqueAttachedListenerIsOnlyRelevantWhenItsLandCanProduceMana(bool canTap)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(payer, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        var forests = Place(game, "Forest", 8);
        var enchanted = canTap ? forests[0] : Place(game, "Mountain").Single();
        if (!canTap) enchanted.Tap();
        var calls = 0;
        var aura = game.Enter(game.Bob, FertileGroundFactory.Create(game.Bob, triggers: null,
            colorPicker: () => { calls++; return ManaColor.Green; }));
        aura.AttachTo(enchanted);

        var cost = canTap ? "{17}{W}" : "{16}{W}";
        var (payment, _) = Select(game, cost);
        payment.Should().NotBeNull();
        payment!.Steps!.Select(a => a.Source).Should().BeEquivalentTo(forests.Append(verge));
        var considered = payment.Steps!;
        ManaPaymentState.TypePaymentOrder(payer, new HashSet<ICard>(), null, considered)
            .Should().Be(canTap ? TapOrder.Ordered : TapOrder.Free);
        if (!canTap) calls.Should().Be(0);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(16 * forests.Count);

        var request = TestPayments.Request(payer, cost);
        var receipt = await Payment.ExecuteAsync(request.Cost, request.Proposal!, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        var producers = forests.Select(forest => forest.Ref).Append(verge.Ref)
            .Concat(Enumerable.Repeat(sun.Ref, forests.Count));
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo(canTap ? producers.Append(aura.Ref) : producers);
        payer.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TapListenerUsesCurrentControllerOrAttachedLand(bool aura)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var forest = Place(game, "Forest").Single();
        var sun = (Permanent)await game.EnterAsync(payer, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        var source = (Permanent)game.Enter(game.Bob, aura ? "Overgrowth" : "Mirari's Wake");
        if (aura) source.AttachTo(forest);
        else game.Services.Effects.Register(ControlEffects.Gain(source, payer));

        ManaPaymentState.TypePaymentOrder(payer, new HashSet<ICard>(), null).Should().Be(TapOrder.Free);
        var request = TestPayments.Request(payer, aura ? "GGGG" : "GGG");
        var named = request.PlanFrom([forest]);
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo(
            new[] { forest.Ref, sun.Ref }.Concat(Enumerable.Repeat(source.Ref, aura ? 2 : 1)));
        payer.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true, "Furnace of Rath")]
    [InlineData(false, true, true, "Furnace of Rath")]
    [InlineData(true, true, false, "Furnace of Rath")]
    [InlineData(false, false, true, "Solitary Confinement")]
    [InlineData(true, true, true, "Solitary Confinement")]
    public async Task LifeCostBeforeLandDamage(bool ownSun, bool named, bool claim = true, string? modifier = null)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        var verge = Place(game, "Hushwood Verge").Single();
        if (claim) await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(ownSun ? payer : game.Bob, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        await game.EnterAsync(game.Bob, "Overabundance");
        if (modifier is not null) await game.EnterAsync(payer, modifier);
        var forest = Place(game, "Forest").Single();
        var confluence = Place(game, "Mana Confluence").Single();
        payer.LoseLife(payer.LifeTotal - 2);

        var request = TestPayments.Request(payer, ownSun ? "WWGGGBB" : "WWGGBB");
        var plan = named ? request.PlanFrom([verge, forest, confluence]) : request.Proposal;
        Assert.NotNull(plan);
        var last = plan with { Activations = [.. plan.Activations.OrderBy(a => a.Source == confluence.Ref)] };
        var prevented = modifier == "Solitary Confinement";
        Assert.Equal(prevented, Payment.Validate(request.Cost, last, request.Context).IsValid);
        Assert.Equal(2, payer.LifeTotal);
        Assert.True(Payment.Validate(request.Cost, plan, request.Context).IsValid);
        var receipt = await Payment.ExecuteAsync(request.Cost, prevented ? last : plan, request.Context, game.Context());
        Assert.True(receipt.Paid);
        Assert.Equal(ownSun ? 7 : 6, receipt.Spent.Count);
        Assert.Equal(prevented ? 1 : modifier == "Furnace of Rath" ? -5 : -2, payer.LifeTotal);
        Assert.True(payer.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("Chromatic Lantern", false)]
    [InlineData("Chromatic Lantern", true)]
    [InlineData("Bria, Riptide Rogue", false)]
    [InlineData("Enduring Vitality", false)]
    [InlineData("Paradise Mantle", false)]
    [InlineData("False Dawn", false)]
    [InlineData("Chromatic Lantern", false, true)]
    [InlineData("Bria, Riptide Rogue", false, true)]
    [InlineData("Paradise Mantle", false, true)]
    public async Task UnrelatedManaModifiersKeepForestsGrouped(string modifier, bool wake, bool lastCounter = false)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var verge = Place(game, "Hushwood Verge").Single();
        await AttachSeasClaim(game);
        var sun = (Permanent)await game.EnterAsync(game.Alice, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        if (wake) game.Enter(game.Alice, "Mirari's Wake");
        const int count = 12;
        var lands = Place(game, "Forest", count);
        if (modifier == "False Dawn")
        {
            game.SetTurn(game.Bob);
            game.Place(game.Bob, "Plains", ZoneType.Library);
            var spell = game.Place(game.Bob, modifier, ZoneType.Hand);
            game.AddMana(game.Bob, "1W");
            Assert.True(await game.CastAsync(game.Bob, spell));
            await game.ResolveAsync();
            Assert.True(game.Services.Replacements.Has<ManaAddition>());
        }
        else game.Place(game.Bob, modifier);
        var requiredSources = lands.Append(verge);
        if (lastCounter)
        {
            var mine = (Permanent)await game.EnterAsync(game.Alice, "Gemstone Mine");
            Majik.Core.Services.CountersService.Remove(mine, CounterType.Mining, 2);
            requiredSources = requiredSources.Append(mine);
        }
        var (payment, _) = Select(game, lastCounter ? "{24}{W}{B}" : wake ? "{37}{W}" : "{24}{W}");
        payment!.Steps!.Select(a => a.Source).Should().BeEquivalentTo(requiredSources);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo((lastCounter ? 32 : 16) * lands.Count);
    }

    [Theory]
    [InlineData(8, false, false)]
    [InlineData(8, true, true)]
    [InlineData(10, true, false)]
    [InlineData(10, false, true)]
    [InlineData(12, false, false)]
    [InlineData(12, false, true)]
    [InlineData(12, true, false)]
    [InlineData(12, true, true)]
    [InlineData(10, false, false, "Fervor")]
    [InlineData(10, false, true, "Fervor")]
    [InlineData(10, true, false, "Fervor", 40, false)]
    [InlineData(8, false, false, "Urborg, Tomb of Yawgmoth")]
    [InlineData(8, false, true, "Urborg, Tomb of Yawgmoth")]
    [InlineData(10, false, false, "Worship")]
    [InlineData(10, false, true, "Worship")]
    [InlineData(10, false, false, "Soul-Scar Mage", 40, false)]
    [InlineData(10, false, false, null, 9)]
    [InlineData(10, false, true, null, 9)]
    [InlineData(12, false, false, "Fervor")]
    [InlineData(12, false, true, "Fervor")]
    [InlineData(12, false, false, "Fervor", 11)]
    [InlineData(12, false, true, "Fervor", 11)]
    [InlineData(12, true, true, "Urborg, Tomb of Yawgmoth", 12)]
    [InlineData(12, true, false, "Urborg, Tomb of Yawgmoth")]
    [InlineData(12, false, false, "Soul-Scar Mage", 8)]
    [InlineData(12, false, true, "Soul-Scar Mage", 8)]
    [InlineData(12, true, false, "Worship", 40, false)]
    [InlineData(12, false, true, "Worship", 11)]
    public async Task MixedLandsBoundNamedPaymentsOffersAndManualLists(
        int count, bool bot, bool impossible, string? modifier = null, int life = 40, bool confluence = true)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        payer.NeverPaysLastLifeForMana = bot;
        payer.SetLifeTotal(life);
        var overabundance = await game.EnterAsync(game.Bob, "Overabundance");
        if (modifier is not null) await game.EnterAsync(game.Bob, modifier);
        var lands = MixedLands(game, count, confluence);
        var cost = ManaCost.Parse(impossible ? $"{{{2 * count - 8}}}{Coloured('W', 8)}" : $"{{{2 * count}}}");
        var request = TestPayments.Request(payer, cost);

        ManaPaymentResolver.ResetSearchStates();
        var proposal = request.Proposal;
        var autoStates = ManaPaymentResolver.SearchStatesTotal;
        // Urborg gives Confluence a way to tap for black without paying life (CR 305.6).
        var loss = count + (confluence && modifier != "Urborg, Tomb of Yawgmoth" ? 1 : 0);
        Assert.Equal(!impossible && life > loss, proposal is not null);
        if (proposal is not null) Assert.True(Payment.Validate(request.Cost, proposal, request.Context).IsValid);

        ManaPaymentResolver.ResetSearchStates();
        var named = request.PlanFrom(lands);
        var namedStates = ManaPaymentResolver.SearchStatesTotal;
        Assert.Equal(!impossible, Payment.Validate(request.Cost, named, request.Context).IsValid);

        ManaPaymentResolver.ResetSearchStates();
        Assert.Equal(!impossible, Payment.IsPayable(request.Cost, request.Context));
        var offerStates = ManaPaymentResolver.SearchStatesTotal;

        ManaPaymentResolver.ResetSearchStates();
        var listed = request.Options;
        var manualStates = ManaPaymentResolver.SearchStatesTotal;
        Assert.Equal(impossible ? 0 : count, listed.Sources.Count);
        output.WriteLine($"Auto: {autoStates}; named: {namedStates}; offer: {offerStates}; manual: {manualStates}");
        Assert.InRange(autoStates, 0, 2 * count);
        Assert.InRange(namedStates, 0, 2 * count);
        Assert.InRange(offerStates, 0, 2 * count);
        Assert.InRange(manualStates, 0, 2 * count * (count + 2));
        Assert.All(lands, land => Assert.False(land.IsTapped));
        Assert.Equal(life, payer.LifeTotal);
        Assert.True(payer.ManaPool.IsEmpty);

        if (impossible) return;
        var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
        Assert.True(receipt.Paid);
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo(
            lands.Select(land => land.Ref).Concat(Enumerable.Repeat(overabundance.Ref, count)));
        Assert.Equal(life - loss, payer.LifeTotal);
    }

    [Theory]
    [InlineData(false, "Azorius Signet")]
    [InlineData(true, "Azorius Signet")]
    [InlineData(false, "Mystic Gate")]
    [InlineData(true, "Mystic Gate")]
    [InlineData(false, "Spire of Industry")]
    [InlineData(true, "Spire of Industry")]
    [InlineData(false, "Horizon Canopy", 2)]
    [InlineData(true, "Horizon Canopy", 2)]
    [InlineData(false, "Horizon Canopy", 3)]
    [InlineData(true, "Horizon Canopy", 3)]
    public async Task TriggeredManaWithFiltersAndLifeCostsStaysBounded(bool bot, string extra, int life = 40)
    {
        using var game = new TestGame(alice: new(Life: life), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        payer.NeverPaysLastLifeForMana = bot;
        await game.EnterAsync(game.Bob, "Overabundance");
        const int count = 10;
        var lands = MixedLands(game, extra == "Azorius Signet" ? count : count - 1, confluence: true);
        var sources = lands.Append(Place(game, extra).Single()).ToList();
        if (extra == "Spire of Industry")
        {
            sources.Add(Place(game, "Spire of Industry").Single());
            sources.Add(Place(game, "Dimir Signet").Single());
        }
        foreach (var impossible in new[] { true, false })
        {
            var request = TestPayments.Request(payer, impossible ? Coloured('R', 10) : "{20}");
            ManaPaymentResolver.ResetSearchStates();
            var proposal = request.Proposal;
            var auto = ManaPaymentResolver.SearchStatesTotal;
            Assert.Equal(!impossible && life > count, proposal is not null);
            if (proposal is not null) Assert.True(Payment.Validate(request.Cost, proposal, request.Context).IsValid);

            ManaPaymentResolver.ResetSearchStates();
            var payable = Payment.IsPayable(request.Cost, request.Context);
            var offer = ManaPaymentResolver.SearchStatesTotal;
            var canName = !impossible && life >= 3;
            Assert.Equal(canName && (!bot || life > count), payable);
            ManaPaymentResolver.ResetSearchStates();
            var listed = request.Options.Sources;
            var manual = ManaPaymentResolver.SearchStatesTotal;
            Assert.Equal(canName ? sources.Count : 0, listed.Count);
            output.WriteLine($"{extra} {life} impossible={impossible} auto={auto} offer={offer} manual={manual}");
            Assert.InRange(auto, 0, impossible ? 0 : 4 * count);
            Assert.InRange(offer, 0, impossible ? 0 : 4 * count);
            Assert.InRange(manual, 0, impossible ? 0 : 4 * count * sources.Count);
            Assert.Equal(life, payer.LifeTotal);
            Assert.All(sources, source => Assert.False(source.IsTapped));
            Assert.True(payer.ManaPool.IsEmpty);
        }
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(6, true)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    [InlineData(12, false)]
    [InlineData(12, true)]
    public async Task OnlyAFundedFilterCanSupplyTheMissingColor(int count, bool bot)
    {
        using var game = new TestGame(alice: new(Life: 40), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        payer.NeverPaysLastLifeForMana = bot;
        await game.EnterAsync(game.Bob, "Overabundance");
        string[] names = ["Forest", "Mountain", "Swamp", "Wastes", "Snow-Covered Forest", "Snow-Covered Mountain",
            "Snow-Covered Swamp", "Snow-Covered Wastes", "Stomping Ground", "Blood Crypt", "Overgrown Tomb"];
        var gate = game.Place(payer, "Mystic Gate");
        var sources = names.Take(count - 1).Select(name => game.Place(payer, name)).Prepend(gate).ToList();
        foreach (var funded in new[] { false, true })
        {
            // The gross output includes white, even when nothing can activate
            // the Gate. Adding the Signet supplies blue and one net mana.
            if (funded) sources.Add(game.Place(payer, "Dimir Signet"));
            var request = TestPayments.Request(payer, $"{{{2 * count - (funded ? 2 : 3)}}}{{W}}{{W}}{{W}}");
            ManaPaymentResolver.ResetSearchStates();
            Assert.Equal(funded, request.Proposal is not null);
            Assert.Equal(funded, Payment.IsPayable(request.Cost, request.Context));
            var named = request.PlanFrom(sources);
            Assert.Equal(funded, Payment.Validate(request.Cost, named, request.Context).IsValid);
            var states = ManaPaymentResolver.SearchStatesTotal;
            ManaPaymentResolver.ResetSearchStates();
            Assert.Equal(funded ? sources.Count : 0, request.Options.Sources.Count);
            var manual = ManaPaymentResolver.SearchStatesTotal;
            output.WriteLine($"{count} lands, funded={funded}, searches={states}, manual={manual}");
            Assert.InRange(states, 0, 12 * count * count);
            Assert.InRange(manual, 0, 4 * count * count * sources.Count);
            Assert.Equal(40, payer.LifeTotal);
            Assert.All(sources.Cast<Permanent>(), source => Assert.False(source.IsTapped));
            if (!funded) continue;
            var receipt = await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context());
            Assert.True(receipt.Paid);
            Assert.Equal(40 - count, payer.LifeTotal);
            Assert.True(payer.ManaPool.IsEmpty);
        }
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public async Task FilterPaymentReservesLifeAfterEveryTrigger(int life, bool payable)
    {
        using var game = new TestGame(alice: new(Life: life), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        await game.EnterAsync(game.Bob, "Overabundance");
        var sources = new[] { "Mystic Gate", "Dimir Signet", "Mana Confluence", "Horizon Canopy", "Forest" }
            .Select(name => (Permanent)game.Place(payer, name)).ToArray();
        // Four lands, two life payments, and two life reserved for the spell.
        var cost = TotalCost.Of([new ManaCostCost("{6}{W}{W}{W}"), new PayLifeCost(2)], payer, ManaSpendContext.None);
        var context = new PaymentContext(payer, game.Services.Effects, game.Services.EventBus);
        var request = new PaymentRequest(cost, context, null);
        Assert.Equal(payable, Payment.IsPayable(cost, context));
        Assert.Equal(payable, request.Proposal is not null);
        var plan = request.PlanFrom(sources);
        Assert.Equal(payable, Payment.Validate(cost, plan, context).IsValid);
        Assert.Equal(life, payer.LifeTotal);
        Assert.All(sources, source => Assert.False(source.IsTapped));
        if (!payable) return;
        Assert.True((await Payment.ExecuteAsync(cost, plan, context, game.Context())).Paid);
        Assert.Equal(0, payer.LifeTotal);
        Assert.True(payer.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(true, false, true)]
    public async Task StandingProtectionPreventsManaTriggerDamageInBothSearches(
        bool shield, bool unpreventable, bool animate = false)
    {
        using var game = new TestGame(alice: new(Life: 2), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        var trigger = (Permanent)await game.EnterAsync(game.Bob, "Overabundance");
        if (animate) game.Services.Effects.Register(TypeEffects.Animation(trigger, []));
        if (shield) Majik.Core.Rules.PlayerStaticAbilities.AddProtectionFromCardType(
            new object(), payer, animate ? CardType.Creature : CardType.Enchantment);
        if (unpreventable) game.Services.Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        var prevented = shield && !unpreventable;
        var lands = MixedLands(game, 3, confluence: false);
        var request = TestPayments.Request(payer, "{6}");
        Assert.Equal(prevented, request.Proposal is not null);
        Assert.Equal(2, payer.LifeTotal);
        var named = request.PlanFrom(lands);
        Assert.True(Payment.Validate(request.Cost, named, request.Context).IsValid);
        Assert.True((await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid);
        Assert.Equal(prevented ? 2 : -1, payer.LifeTotal);
    }

    [Theory]
    [InlineData(1, 2, false)]
    [InlineData(1, 3, true)]
    [InlineData(2, 3, false)]
    [InlineData(2, 4, true)]
    public async Task OnlyEarlierLifePayingTapsCanPreventTheLastLifePayment(int triggers, int life, bool pays)
    {
        using var game = new TestGame(alice: new(Life: life), format: Majik.Core.Rules.GameFormat.Legacy);
        for (var i = 0; i < triggers; i++) await game.EnterAsync(game.Bob, "Overabundance");
        var lands = MixedLands(game, 3, confluence: false).Concat(Place(game, "Mana Confluence", 2)).ToArray();
        var request = TestPayments.Request(game.Alice, $"{{{lands.Length * (1 + triggers)}}}");

        ManaPaymentResolver.ResetSearchStates();
        var named = request.PlanFrom(lands);
        if (pays) Assert.Equal(0, ManaPaymentResolver.OrderedSearchStatesTotal);
        Assert.Equal(pays, Payment.Validate(request.Cost, named, request.Context).IsValid);
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        if (!pays) return;

        named.Activations.Take(2).Select(a => a.Source).Should().BeEquivalentTo(lands.TakeLast(2).Select(l => l.Ref));
        Assert.True((await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid);
        Assert.Equal(life - 2 - triggers * lands.Length, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Lifelink")]
    [InlineData("Infect")]
    public async Task TriggeredDamageWithOtherLifeOrPoisonResultsStaysOrdered(string keyword)
    {
        using var game = new TestGame(alice: new(Life: 2), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        var source = (Enchantment)NamedCardFactory.Create("Overabundance", payer);
        source.AddAbility(new KeywordAbility(keyword, source, payer));
        game.Enter(payer, source);
        MixedLands(game, 3, confluence: false);

        ManaPaymentResolver.ResetSearchStates();
        var request = TestPayments.Request(payer, "{6}");
        var plan = request.Proposal;
        Assert.NotNull(plan);
        Assert.True(ManaPaymentResolver.OrderedSearchStatesTotal > 0);
        Assert.Equal((2, 0), (payer.LifeTotal, payer.PoisonCounters));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal((2, keyword == "Infect" ? 3 : 0), (payer.LifeTotal, payer.PoisonCounters));
    }

    [Fact]
    public async Task NoncreatureManaDamageIgnoresCreatureSourceReplacement()
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        await game.EnterAsync(game.Bob, "Overabundance");
        await game.EnterAsync(game.Bob, "Gratuitous Violence");
        Assert.True(game.Services.Replacements.Has<DamageIntent>());
        const int count = 10;
        var lands = MixedLands(game, count, confluence: false);

        var (payment, states) = Select(game, "{20}");
        Assert.NotNull(payment);
        payment.Steps!.Select(step => step.Source).Should().BeEquivalentTo(lands);
        Assert.Equal(0, states);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, 2 * count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DamageScopeRespectsEffectiveSourceTypeAndControl(bool animate)
    {
        using var game = new TestGame(alice: new(Life: 3), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        var source = (Permanent)await game.EnterAsync(game.Bob, "Overabundance");
        if (animate)
        {
            await game.EnterAsync(game.Bob, "Gratuitous Violence");
            game.Services.Effects.Register(TypeEffects.Animation(source, []));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 2, 2, true));
        }
        else
        {
            var worship = (Permanent)await game.EnterAsync(game.Bob, "Worship");
            game.Services.Effects.Register(ControlEffects.Gain(worship, payer));
            game.Place(payer, "Hill Giant");
        }

        var lands = MixedLands(game, 3, confluence: false);
        var (payment, states) = Select(game, "{6}");
        Assert.Equal(!animate, payment is not null);
        Assert.True(states > 0);
        var request = TestPayments.Request(payer, "{6}");
        Assert.True((await Payment.ExecuteAsync(request.Cost, request.PlanFrom(lands), request.Context, game.Context())).Paid);
        Assert.Equal(animate ? -3 : 1, payer.LifeTotal);
    }

    [Fact]
    public async Task AReplacementThatFirstAppliesAfterATapStaysInTheOrderedSearch()
    {
        using var game = new TestGame(alice: new(Life: 5), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        await game.EnterAsync(game.Bob, "Overabundance");
        var lands = MixedLands(game, 3, confluence: false);
        await game.EnterAsync(game.Bob, "Worship");
        await game.EnterAsync(game.Bob, "Soul-Scar Mage");
        var doubleBelowFive = new DamageDoubleReplacement(hit =>
            hit.TargetPlayer is { } player && hit.LifeBeforeDamage(player) < 5);
        game.Services.Replacements.Register<DamageIntent>(doubleBelowFive);

        var (payment, states) = Select(game, "{6}");
        Assert.Null(payment);
        Assert.True(states > 0);
        Assert.Equal(5, payer.LifeTotal);
        Assert.All(lands, land => Assert.False(land.IsTapped));

        var request = TestPayments.Request(payer, "{6}");
        var receipt = await Payment.ExecuteAsync(request.Cost, request.PlanFrom(lands), request.Context, game.Context());
        Assert.True(receipt.Paid);
        Assert.Equal(0, payer.LifeTotal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Gratuitous Violence")]
    [InlineData("Furnace of Rath")]
    [InlineData("Worship", true)]
    [InlineData("Worship")]
    [InlineData("Soul-Scar Mage")]
    [InlineData("Fervor")]
    [InlineData("Urborg, Tomb of Yawgmoth", false, 6)]
    [InlineData("Solitary Confinement", true)]
    [InlineData(null, false, 3, true)]
    [InlineData("Worship", true, 3, true)]
    [InlineData("Furnace of Rath", false, 3, true)]
    [InlineData("Urborg, Tomb of Yawgmoth", false, 3, true)]
    [InlineData(null, false, 3, false, "Cabal Coffers")]
    [InlineData("Urborg, Tomb of Yawgmoth", false, 3, false, "Cabal Stronghold")]
    [InlineData("Fervor", false, 3, false, "Phyrexian Altar")]
    [InlineData("Worship", true, 3, false, "Phyrexian Tower")]
    [InlineData(null, false, 3, false, "Gemstone Mine")]
    [InlineData("Worship", true, 3, false, "Cabal Coffers", true)]
    [InlineData("Furnace of Rath", false, 3, false, "Cabal Stronghold", true)]
    [InlineData("Gisela, Blade of Goldnight", true, 3, false, "Cabal Coffers", true)]
    [InlineData("Damping Sphere", false, 3, false, "Cabal Stronghold", true)]
    public async Task TriggeredDamageSearchAgreesWithOrderedPayments(string? replacement, bool own = false,
        int count = 8, bool filters = false, string? mixed = null, bool lastMiningCounter = false)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        await game.EnterAsync(game.Bob, "Overabundance");
        game.Place(payer, "Hill Giant");
        if (replacement is not null)
            await game.EnterAsync(own ? payer : game.Bob, replacement);
        Permanent[] lands = mixed is not null
            ? [(Permanent)await game.EnterAsync(payer, mixed), .. Place(game, "Swamp"),
                .. Place(game, "Mystic Gate"), .. Place(game, "Mana Confluence"), .. Place(game, "Plains")]
            : filters
                ? new[] { "Dimir Signet", "Mystic Gate", "Spire of Industry", "Mana Confluence", "Forest", "Horizon Canopy" }
                    .Select(name => (Permanent)game.Place(payer, name)).ToArray()
                : [.. MixedLands(game, count, confluence: true), .. Place(game, "Shivan Reef")];
        if (lastMiningCounter)
        {
            var mine = (Permanent)await game.EnterAsync(payer, "Gemstone Mine");
            CountersService.Remove(mine, CounterType.Mining, 2);
            lands = [.. lands, mine];
        }

        var costs = new[] { "{2}", "{6}", filters ? "{W}{W}{W}" : "{9}", "{6}{W}{W}", "{3}{G}{G}{G}", "{3}{S}", "{3}{C}{C}", "{4}{U/R}{B}" };
        var random = new System.Random(6716);
        for (var sample = 0; sample < 80; sample++)
        {
            var life = random.Next(1, 17);
            payer.SetLifeTotal(life);
            var keepLastLife = random.Next(2) == 0;
            var reserved = random.Next(4) == 0 ? 2 : 0;
            var cost = ManaCost.Parse(costs[random.Next(costs.Length)]);
            var options = lands.Where(_ => random.Next(3) != 0)
                .Select(land => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(land, game.Services.Effects)
                    .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, payer))
                    .SelectMany(a => ProjectedManaAbility.For(a, null, includeFeeders: true, demand: cost.MaximumManaPayment))
                    .ToArray()).Where(group => group.Count != 0).ToArray();
            if (options.Length == 0) continue;

            var everySource = random.Next(4) == 0;
            var manual = everySource || random.Next(2) == 0;
            var required = manual && !everySource ? random.Next(options.Length) : -1;
            var anyWitness = !manual && random.Next(2) == 0;
            List<IManaAbility>? expected;
            using (ManaPaymentResolver.WithoutPlainPhase())
            using (ManaPaymentResolver.WithoutGrouping())
                expected = ManaPaymentResolver.FindOrderedPayment(payer.ManaPool, options, cost, null,
                    everySource, required, manual, keepLastLife, reserved, anyWitness);
            var actual = ManaPaymentResolver.FindPayment(payer.ManaPool, options, cost, null,
                everySource, required, manual, keepLastLife, reserved, anyWitness);

            Assert.True((expected is null) == (actual is null),
                $"Sample {sample}, {replacement}, {cost.ToBraceString()}, life {life}, reserved {reserved}, keep {keepLastLife}");
            if (actual is not null)
            {
                ManaPaymentState Replay(IEnumerable<IManaAbility> steps)
                {
                    var state = ManaPaymentState.Start(payer);
                    foreach (var step in steps)
                    {
                        var projected = step as ProjectedManaAbility;
                        state = Assert.Single(state.Advance(step, null, projected?.ActivationPayment, projected?.CostObjects,
                            keepLastLife: keepLastLife, reservedLife: reserved)).After;
                    }
                    return state;
                }
                var after = Replay(actual);
                Assert.True(after.CanFinish(null, reserved, keepLastLife));
                Assert.True(after.Pool.CanPay(cost));
                if (everySource && mixed is not null)
                {
                    var reference = Replay(expected!);
                    Assert.True(after.Life - after.Damage >= reference.Life - reference.Damage,
                        $"Named payment {mixed}, sample {sample}, {cost.ToBraceString()}, life {life}");
                }
            }
            Assert.Equal(life, payer.LifeTotal);
            Assert.All(lands, land => Assert.False(land.IsTapped));
        }
    }

    [Theory]
    [InlineData("Phyrexian Altar", 3)]
    [InlineData("Phyrexian Altar", 4)]
    [InlineData("Phyrexian Altar", 5)]
    [InlineData("Phyrexian Tower", 3)]
    [InlineData("Phyrexian Tower", 4)]
    [InlineData("Phyrexian Tower", 5)]
    public async Task NamedSacrificeEndsStandingProtection(string outlet, int life)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        game.SetTurn(payer, turn: 4);
        var trigger = await game.EnterAsync(game.Bob, "Overabundance");
        game.Script(payer).QueueChoice(options => [options.Single(o => o is CardType.Enchantment)]);
        var angel = await game.EnterAsync(payer, "Serra's Emissary");
        await game.ResolveAsync();
        Assert.True(Majik.Core.Rules.Protection.IsProtectedFrom(payer, trigger));
        var sources = new[] { outlet, "Forest", "Swamp", "Mana Confluence", "Mana Confluence" }
            .Select(name => (Permanent)game.Place(payer, name)).ToArray();
        payer.SetLifeTotal(life);
        var tower = outlet == "Phyrexian Tower";
        var request = TestPayments.Request(payer, tower ? "{11}" : "{9}");
        Assert.Null(request.CheckSources(sources));
        var plan = request.PlanFrom(sources);
        Assert.True(Payment.Validate(request.Cost, plan, request.Context).IsValid);
        Assert.Equal(sources[0].Ref, plan.Activations.Last().Source);
        // A named payment may spend the last life. It may not pay life it no
        // longer has after unprotected land taps (CR 119.4, 605.4a, 702.16e).
        if (life == 3)
        {
            var unsafeOrder = plan with { Activations = [.. plan.Activations.OrderBy(a =>
                Array.FindIndex(sources, source => source.Ref == a.Source))] };
            Assert.False(Payment.Validate(request.Cost, unsafeOrder, request.Context).IsValid);
            Assert.False((await Payment.ExecuteAsync(request.Cost, unsafeOrder, request.Context, game.Context())).Paid);
        }
        Assert.True(payer.ManaPool.IsEmpty);
        Assert.Equal(life, payer.LifeTotal);
        Assert.All(sources, source => Assert.False(source.IsTapped));
        Assert.Equal(ZoneType.Battlefield, angel.Zone);
        var receipt = await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context());
        Assert.True(receipt.Paid);
        Assert.Equal(life - (tower ? 3 : 2), payer.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, angel.Zone);
        Assert.False(Majik.Core.Rules.Protection.IsProtectedFrom(payer, trigger));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedLifePreferenceWithFilterAndReflectedMana(bool reverse)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        await game.EnterAsync(game.Bob, "Overabundance");
        await game.EnterAsync(game.Bob, "Urborg, Tomb of Yawgmoth");
        var sources = new[] { "Mystic Gate", "Reflecting Pool", "Plains", "Mana Confluence" }
            .Select(name => (Permanent)game.Place(payer, name)).ToArray();
        if (reverse) Array.Reverse(sources);
        payer.SetLifeTotal(5);
        var request = TestPayments.Request(payer, "{W}{W}{W}");
        var plan = request.PlanFrom(sources);
        var options = sources.Select(land => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(land, game.Services.Effects)
            .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, payer))
            .SelectMany(a => ProjectedManaAbility.For(a, null, includeFeeders: true, demand: 3)).ToArray()).ToArray();
        using (ManaPaymentResolver.WithoutGrouping())
        using (ManaPaymentResolver.WithoutPlainPhase())
        {
            var ordered = ManaPaymentResolver.FindOrderedPayment(payer.ManaPool, options, request.Mana, null,
                everySource: true, required: -1, manual: false, keepLastLife: false, reservedLife: 0);
            Assert.NotNull(ordered);
            Assert.Equal(0, ordered.Sum(a => a.ExtraCost?.Life ?? 0));
        }
        Assert.True(Payment.Validate(request.Cost, plan, request.Context).IsValid);
        Assert.Equal(5, payer.LifeTotal);
        Assert.All(sources, source => Assert.False(source.IsTapped));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal(1, payer.LifeTotal);
    }

    [Theory]
    [InlineData("Cabal Coffers", 7, true)]
    [InlineData("Cabal Coffers", 6, false)]
    [InlineData("Cabal Stronghold", 7, true)]
    [InlineData("Cabal Stronghold", 6, false)]
    [InlineData("Gemstone Mine", 7, true)]
    [InlineData("Gemstone Mine", 6, false)]
    public async Task MixedDamageBudgetReservesLifeWhilePayingTheActualSource(string extra, int life, bool pays)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.SetLifeTotal(life);
        await game.EnterAsync(game.Bob, "Overabundance");
        var mine = extra == "Gemstone Mine";
        var special = (Permanent)await game.EnterAsync(payer, extra);
        if (mine) CountersService.Remove(special, CounterType.Mining, 2);
        Permanent[] sources = [special, .. Place(game, "Swamp"), .. Place(game, "Snow-Covered Swamp"),
            .. Place(game, "Mana Confluence")];
        // Two Swamps make the paid land's output {B}{B} plus the trigger.
        // Require the coloured output so Stronghold cannot simply tap for {C}.
        var mana = mine ? "{4}{R}{R}{G}{G}" : extra == "Cabal Coffers" ? "{5}{B}{B}" : "{B}{B}{B}{B}{B}{B}";
        var total = TotalCost.Of([new ManaCostCost(mana), new PayLifeCost(2)], payer, ManaSpendContext.None);
        var request = new PaymentRequest(total, PaymentContext.For(payer), null);
        var plan = request.PlanFrom(sources);
        Assert.Equal(pays, Payment.Validate(total, plan, request.Context).IsValid);
        Assert.Equal(life, payer.LifeTotal);
        Assert.All(sources, source => Assert.False(source.IsTapped));
        if (mine) Assert.Equal(1, special.Counters.Count(CounterType.Mining));
        if (!pays) return;
        Assert.True((await Payment.ExecuteAsync(total, plan, request.Context, game.Context())).Paid);
        Assert.Equal(0, payer.LifeTotal);
        if (mine) Assert.Equal(ZoneType.Graveyard, special.Zone);
    }

    [Theory]
    [InlineData("Cabal Coffers", 9, true, 40, "{18}", true)]
    [InlineData("Cabal Stronghold", 9, false, 40, "{1}{U}{U}{U}{U}{U}", false)]
    [InlineData("Phyrexian Altar", 7, true, 9, "{8}{W}{W}{W}{W}{W}{W}", false)]
    [InlineData("Gemstone Mine", 9, false, 9, "{12}{R}{R}{R}{R}", true)]
    [InlineData("Gemstone Mine", 9, false, 9, "{14}{W}{W}", true)]
    [InlineData("Cabal Coffers", 7, true, 40, "{15}", false)]
    [InlineData("Cabal Stronghold", 9, false, 40, "{18}", true)]
    public async Task MixedDamageBudget(string extra, int count, bool confluence, int life, string cost, bool pays)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        payer.SetLifeTotal(life);
        await game.EnterAsync(game.Bob, "Overabundance");
        var lands = MixedLands(game, count, confluence);
        await game.EnterAsync(payer, extra);
        if (extra == "Gemstone Mine") game.Place(payer, "Mystic Gate");
        if (extra == "Phyrexian Altar") game.Place(payer, "Hill Giant");
        var request = TestPayments.Request(payer, cost);
        ManaPaymentResolver.ResetSearchStates();
        var plan = request.Proposal;
        var auto = ManaPaymentResolver.SearchStatesTotal;
        ManaPaymentResolver.ResetSearchStates();
        var offer = Payment.IsPayable(request.Cost, request.Context);
        var offered = ManaPaymentResolver.SearchStatesTotal;
        ManaPaymentResolver.ResetSearchStates();
        var options = request.Options;
        var listed = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"{extra} states {auto}, {offered}, {listed}");
        Assert.Equal(pays, plan is not null);
        Assert.Equal(pays, offer);
        Assert.Equal(pays, options.Sources.Count > 0);
        Assert.Equal(life, payer.LifeTotal);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        Assert.InRange(auto, 0, 64 * count);
        Assert.InRange(offered, 0, 40 * count);
        Assert.InRange(listed, 0, 40 * count * count + 200);
        if (plan is null) return;
        Assert.True(Payment.Validate(request.Cost, plan, request.Context).IsValid);
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.True(payer.LifeTotal > 0);
    }

    [Theory]
    [InlineData("Cabal Coffers", "Worship", 6)]
    [InlineData("Cabal Coffers", "Worship", 8)]
    [InlineData("Cabal Stronghold", "Worship", 8)]
    [InlineData("Cabal Coffers", "Furnace of Rath", 8)]
    [InlineData("Cabal Stronghold", "Gisela, Blade of Goldnight", 8)]
    [InlineData("Cabal Coffers", "Serra's Emissary", 8)]
    public async Task UnpayableColorsWithDepartingAndVariableSourcesStayBounded(
        string producer, string damageReplacement, int lands)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = true;
        payer.SetLifeTotal(40);
        await game.EnterAsync(game.Bob, "Overabundance");
        if (damageReplacement == "Serra's Emissary")
            game.Script(payer).QueueChoice(options => [options.Single(o => o is CardType.Enchantment)]);
        await game.EnterAsync(payer, damageReplacement);
        game.Place(payer, "Hill Giant");
        string[] names = ["Forest", "Plains", "Swamp", "Mountain", "Wastes",
            "Snow-Covered Forest", "Snow-Covered Plains", "Snow-Covered Swamp"];
        var sources = names.Take(lands).Select(name => (Permanent)game.Place(payer, name)).ToArray();
        var variable = (Permanent)await game.EnterAsync(payer, producer);
        var mine = (Permanent)await game.EnterAsync(payer, "Gemstone Mine");
        CountersService.Remove(mine, CounterType.Mining, 2);

        var request = TestPayments.Request(payer, "{1}{U}{U}{U}");
        ManaPaymentResolver.ResetSearchStates();
        Assert.Null(request.Proposal);
        var states = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"{producer} and {damageReplacement} at {lands} lands visited {states} states");
        Assert.InRange(states, 0, 64 * lands);
        Assert.Equal(40, payer.LifeTotal);
        Assert.All(sources.Append(variable).Append(mine), land => Assert.False(land.IsTapped));
        Assert.Equal(1, mine.Counters.Count(CounterType.Mining));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartureCanRestoreTheColorOfCappedMana(bool overabundance)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        await game.EnterAsync(game.Bob, "Damping Sphere");
        if (overabundance) await game.EnterAsync(game.Bob, "Overabundance");
        var swamp = Place(game, "Swamp").Single();
        swamp.Tap();
        var sacrifice = Place(game, "Swamp").Single();
        game.Services.Effects.Register(TypeEffects.Animation(sacrifice, []));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(sacrifice, 2, 2, true));
        sacrifice.Tap();
        var tower = Place(game, "Phyrexian Tower").Single();
        var wastes = Place(game, "Wastes", 2);
        var coffers = Place(game, "Cabal Coffers").Single();

        // Before the sacrifice, both producers' two {B} are capped to {C}.
        // Only Coffers can produce {B} once Tower has removed a tapped Swamp.
        var request = TestPayments.Request(payer, "{B}");
        var plan = request.PlanFrom([coffers, tower, .. wastes]);
        Assert.True(Payment.Validate(request.Cost, plan, request.Context).IsValid);
        Assert.Equal(coffers.Ref, plan.Activations.Last().Source);
        Assert.Equal(ZoneType.Battlefield, sacrifice.Zone);
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal(ZoneType.Graveyard, sacrifice.Zone);
    }

    private static Permanent[] MixedLands(TestGame game, int count, bool confluence)
    {
        string[] names = ["Forest", "Plains", "Island", "Swamp", "Mountain", "Wastes",
            "Snow-Covered Forest", "Snow-Covered Plains", "Snow-Covered Island", "Snow-Covered Swamp",
            "Snow-Covered Mountain", "Snow-Covered Wastes"];
        return names.Take(count).Select((name, index) =>
            (Permanent)game.Place(game.Alice, confluence && index == count - 1 ? "Mana Confluence" : name)).ToArray();
    }

    [Theory]
    [InlineData(6, false, false, false, 20, true)]
    [InlineData(11, false, false, false, 20, true)]
    [InlineData(6, true, false, false, 20, true)]
    [InlineData(11, true, false, false, 20, true)]
    [InlineData(11, true, false, false, 11, false)]
    [InlineData(11, true, true, false, 13, true)]
    [InlineData(11, true, true, false, 12, false)]
    [InlineData(11, false, false, true, 13, true)]
    [InlineData(11, false, false, true, 12, false)]
    public async Task FixedTriggeredDamageUsesTheCompactSearch(
        int count, bool keepsLastLife, bool confluence, bool reserveLife, int life, bool expected)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = keepsLastLife;
        payer.LoseLife(payer.LifeTotal - life);
        await game.EnterAsync(game.Bob, "Overabundance");
        string[] names = ["Forest", "Plains", "Island", "Swamp", "Mountain", "Wastes",
            "Snow-Covered Forest", "Snow-Covered Plains", "Snow-Covered Island", "Snow-Covered Swamp", "Snow-Covered Mountain"];
        if (confluence) names[^1] = "Mana Confluence";
        var lands = names.Take(count).Select(name => game.Place(payer, name)).ToArray();
        var mana = $"{{{count * 2}}}";
        if (reserveLife)
        {
            var context = new PaymentContext(payer, game.Services.Effects, game.Services.EventBus);
            var cost = TotalCost.Of([new ManaCostCost(mana), new PayLifeCost(2)], payer, ManaSpendContext.None);
            ManaPaymentResolver.ResetSearchStates();
            var plan = Payment.Propose(cost, context);
            Assert.Equal(expected, plan != null);
            if (plan is not null)
            {
                Assert.True(Payment.Validate(cost, plan, context).IsValid);
                Assert.True((await Payment.ExecuteAsync(cost, plan, context, game.Context())).Paid);
                Assert.Equal(0, payer.LifeTotal);
            }
        }
        else
        {
            var (payment, _) = Select(game, mana);
            Assert.Equal(expected, payment != null);
            if (payment is not null)
                payment.Steps!.Select(a => a.Source).Should().BeEquivalentTo(lands);
        }
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(4 * count);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task DamageReplacementsLeaveFiniteShieldsIntactUntilExecution(int lifeCost, bool pays)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        var lands = Place(game, "Forest", 2);
        await game.EnterAsync(game.Bob, "Overabundance");
        var shield = new PreventNextNDamageToAnyTargetShield(1);
        game.Services.Replacements.Register<DamageIntent>(shield);
        payer.LoseLife(payer.LifeTotal - 3);
        var context = new PaymentContext(payer, game.Services.Effects, game.Services.EventBus);
        var cost = TotalCost.Of([new ManaCostCost("{G}{G}{G}{G}"), new PayLifeCost(lifeCost)], payer, ManaSpendContext.None);
        var plan = Payment.PlanFrom(cost, context, lands.Cast<ICard>().ToArray());
        Assert.Equal(pays, Payment.Validate(cost, plan, context).IsValid);
        Assert.Equal(1, shield.RemainingPool);
        Assert.Equal(3, payer.LifeTotal);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        var receipt = await Payment.ExecuteAsync(cost, plan, context, game.Context());
        Assert.Equal(pays, receipt.Paid);
        Assert.Equal(pays ? 0 : 1, shield.RemainingPool);
        Assert.Equal(pays ? 0 : 3, payer.LifeTotal);
    }

    [Theory]
    [InlineData("finite", 3, 3, 20)]
    [InlineData("palm", 3, 3, 18)]
    [InlineData("worship", 2, 1, 20)]
    public async Task ConsecutiveDamageKeepsLifeAndShieldsTogether(string protection, int life, int lifeCost, int foeLife)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        var lands = Place(game, "Forest", 2);
        await game.EnterAsync(game.Bob, "Overabundance");
        if (protection == "worship")
        {
            await game.EnterAsync(payer, "Worship");
            game.Place(payer, "Hill Giant");
        }
        else if (protection == "palm")
        {
            await ResolvePalm(game);
            await ResolvePalm(game);
        }
        else
        {
            game.Services.Replacements.Register<DamageIntent>(new PreventNextNDamageToAnyTargetShield(1));
            game.Services.Replacements.Register<DamageIntent>(new PreventNextNDamageToAnyTargetShield(1));
        }

        payer.LoseLife(payer.LifeTotal - life);
        var context = new PaymentContext(payer, game.Services.Effects, game.Services.EventBus);
        var cost = TotalCost.Of([new ManaCostCost("{G}{G}{G}{G}"), new PayLifeCost(lifeCost)], payer, ManaSpendContext.None);
        var proposal = Payment.Propose(cost, context);
        Assert.NotNull(proposal);
        var plan = Payment.PlanFrom(cost, context, lands.Cast<ICard>().ToArray());
        Assert.True(Payment.Validate(cost, plan, context).IsValid);
        Assert.Equal(life, payer.LifeTotal);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.True((await Payment.ExecuteAsync(cost, plan, context, game.Context())).Paid);
        Assert.Equal(0, payer.LifeTotal);
        Assert.Equal(foeLife, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManaRiderRespectsReturnedDamageBeforeReservedLife(bool hitsPayer)
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        var land = Place(game, "Forest").Single();
        await game.EnterAsync(hitsPayer ? payer : game.Bob, "Overabundance");
        await ResolvePalm(game);
        payer.LoseLife(payer.LifeTotal - 2);
        var context = new PaymentContext(payer, game.Services.Effects, game.Services.EventBus);
        var mana = new ManaCostCost("{G}{G}");
        var cost = TotalCost.Of([mana, new PayLifeCost(2)], payer, ManaSpendContext.None);
        var plan = Payment.Propose(TotalCost.Of([mana], payer, ManaSpendContext.None), context);
        Assert.NotNull(plan);
        Assert.Equal(!hitsPayer, Payment.Validate(cost, plan, context).IsValid);
        var receipt = await Payment.ExecuteAsync(cost, plan, context, game.Context());
        Assert.Equal(!hitsPayer, receipt.Paid);
        Assert.Equal(!hitsPayer, land.IsTapped);
        Assert.Equal(hitsPayer ? 2 : 0, payer.LifeTotal);
        Assert.Equal(hitsPayer ? 20 : 19, game.Bob.LifeTotal);
        Assert.True(payer.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task WorshipChecksWhetherItsCreatureSurvivesThePaymentPrefix()
    {
        using var game = new TestGame(format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        var lands = Place(game, "Forest", 2);
        var creature = (Permanent)game.Place(payer, "Wild Cantor");
        await game.EnterAsync(payer, "Worship");
        await game.EnterAsync(game.Bob, "Overabundance");
        payer.LoseLife(payer.LifeTotal - 2);

        var context = new PaymentContext(payer, game.Services.Effects, game.Services.EventBus);
        var cost = TotalCost.Of([new ManaCostCost("{G}{G}{G}{G}{G}"), new PayLifeCost(1)], payer, ManaSpendContext.None);
        var plan = Payment.PlanFrom(cost, context, lands.Cast<ICard>().Append(creature).ToArray());
        Assert.True(Payment.Validate(cost, plan, context).IsValid);
        var sacrificeFirst = plan with { Activations = [..plan.Activations.OrderByDescending(use => use.Source == creature.Ref)] };
        Assert.False(Payment.Validate(cost, sacrificeFirst, context).IsValid);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(2, payer.LifeTotal);
        Assert.True((await Payment.ExecuteAsync(cost, plan, context, game.Context())).Paid);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(0, payer.LifeTotal);
    }

    private static async Task ResolvePalm(TestGame game)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Deflecting Palm", ZoneType.Hand);
        game.AddMana(game.Alice, "RW");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
    }

    private static async Task<Permanent> AttachSeasClaim(TestGame game)
    {
        game.SetTurn(game.Bob);
        var mountain = (Permanent)game.Place(game.Bob, "Mountain");
        var aura = game.Place(game.Bob, "Sea's Claim", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        (await game.CastAsync(game.Bob, aura, mountain)).Should().BeTrue();
        await game.ResolveAsync();
        CurrentCharacteristics.HasSubtype(mountain, CardSubtype.Island).Should().BeTrue();
        game.SetTurn(game.Alice);
        return mountain;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedSourcesUnderAFixedGrantKeepAValidPaymentWithAndWithoutThePlainFrontier(bool painLand)
    {
        using var game = new TestGame(alice: new(Life: 2));
        game.SetTurn(game.Alice);
        var verge = Place(game, "Hushwood Verge").Single();
        GiveOpponentLandGrant(game, dryad: true);
        Place(game, "Forest", 3);
        Place(game, "Wastes", 2);
        Place(game, "Wall of Roots");
        var filter = Place(game, "Dimir Signet").Single();
        var alternative = painLand ? Place(game, "Llanowar Wastes").Single() : null;
        game.AddMana(game.Alice, "GU");

        const string cost = "{4}{C}{W}{B}";
        var (payment, _) = Select(game, cost);
        var sources = payment!.Steps!.Select(step => step.Source).ToArray();
        sources.Should().Contain(verge);
        sources.Should().Contain(source => source == filter || source == alternative);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(500);

        using (ManaPaymentResolver.WithoutGrouping())
        using (ManaPaymentResolver.WithoutPlainPhase())
            Select(game, cost).Payment.Should().NotBeNull();

        var request = TestPayments.Request(game.Alice, cost);
        request.Proposal.Should().NotBeNull();
        request.Check(PaymentAnswer.Of(request.Proposal!)).Should().BeNull();
        (await Payment.ExecuteAsync(request.Cost, request.Proposal!, request.Context, game.Context())).Paid.Should().BeTrue();
        game.Alice.LifeTotal.Should().BeGreaterThan(0);
    }

    private static void GiveOpponentLandGrant(TestGame game, bool dryad)
    {
        var island = (Permanent)game.Place(game.Bob, "Island");
        if (dryad)
        {
            game.Enter(game.Bob,
                DryadOfTheIlysianGroveFactory.Create(game.Bob, game.Services.Effects, game.Services.EventBus));
            CurrentCharacteristics.HasSubtype(island, CardSubtype.Plains).Should().BeTrue();
        }
        else
        {
            game.Enter(game.Bob,
                YavimayaCradleOfGrowthFactory.Create(game.Bob, game.Services.Effects, game.Services.EventBus));
            CurrentCharacteristics.HasSubtype(island, CardSubtype.Forest).Should().BeTrue();
        }
    }

    // Each filter nets one mana, so one Wastes and N filters make N + 1.
    [Theory]
    [InlineData("Darkwater Catacombs", 50)]
    [InlineData("Darkwater Catacombs", 100)]
    [InlineData("Dimir Signet", 50)]
    [InlineData("Dimir Signet", 100)]
    public void OneFeederAndManyFilters_AreAnsweredWithinTheBound(string filter, int count)
    {
        using var game = new TestGame();
        var wastes = Place(game, "Wastes")[0];
        var filters = Place(game, filter, count);

        var (none, refused) = Select(game, $"{{{count + 2}}}");

        none.Should().BeNull();
        refused.Should().BeLessThanOrEqualTo(3 * count);

        var (payment, states) = Select(game, $"{{{count + 1}}}");

        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().OnlyHaveUniqueItems().And.HaveCount(count + 1);
        payment.Steps![0].Source.Should().BeSameAs(wastes);
        states.Should().BeLessThanOrEqualTo(3 * count);
        filters.Should().OnlyContain(f => !f.IsTapped, "a question changes nothing");
        wastes.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Units.Should().BeEmpty();
    }

    // The total would pay it: each filter makes only one {U}.
    [Theory]
    [InlineData("Darkwater Catacombs", 50)]
    [InlineData("Darkwater Catacombs", 100)]
    [InlineData("Dimir Signet", 100)]
    public void AColourShortfall_IsRefusedWithinTheBound(string filter, int count)
    {
        using var game = new TestGame();
        Place(game, "Wastes");
        Place(game, filter, count);

        var (none, refused) = Select(game, Coloured('U', count + 1));
        var (payment, states) = Select(game, Coloured('U', count));

        none.Should().BeNull();
        payment.Should().NotBeNull();
        // Which colour paid each price is kept: a state for each count of
        // filters and of {U} left.
        refused.Should().BeLessThanOrEqualTo((long)count * count);
        states.Should().BeLessThanOrEqualTo((long)count * count);
    }

    // Raw total would pay it: the {C} is the Wastes's, and the first filter
    // needs it (CR 601.2g). No bound on the total disproves this.
    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void TheFeedersOwnColourToo_IsRefusedWithinTheBound(int count)
    {
        using var game = new TestGame();
        Place(game, "Wastes");
        Place(game, "Darkwater Catacombs", count);

        var (none, refused) = Select(game, "{C}" + Coloured('U', count));

        none.Should().BeNull();
        refused.Should().BeInRange(1, (long)count * count);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void WithNoFeeder_ManyFiltersMakeNothing(int count)
    {
        using var game = new TestGame();
        var filters = Place(game, "Darkwater Catacombs", count);

        var (none, states) = Select(game, "{1}");

        none.Should().BeNull();
        states.Should().BeLessThanOrEqualTo(count);
        filters.Should().OnlyContain(f => !f.IsTapped);
    }

    // Two kinds of filter: the states are one count for each.
    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    public void AMixedBoard_IsBoundedByTheCountOfEachKind(int each)
    {
        using var game = new TestGame();
        Place(game, "Wastes");
        Place(game, "Forest", 2);
        Place(game, "Darkwater Catacombs", each);
        Place(game, "Mossfire Valley", each);

        var most = 2 * each + 3;
        var (none, refused) = Select(game, $"{{{most + 1}}}");
        var (payment, states) = Select(game, $"{{{most}}}");

        none.Should().BeNull();
        payment.Should().NotBeNull();
        payment!.Steps.Should().HaveCount(most);
        refused.Should().BeLessThanOrEqualTo(3L * (each + 1) * (each + 1));
        states.Should().BeLessThanOrEqualTo(3L * (each + 1) * (each + 1));
    }

    // A source that must be used is not taken for one that need not be.
    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void NamedFilters_AllPayWithinTheBound(int count)
    {
        using var game = new TestGame();
        var sources = Place(game, "Wastes").Concat(Place(game, "Dimir Signet", count)).ToArray<ICard>();
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        ManaPaymentResolver.ResetSearchStates();
        resolver.SourcesPay(game.Alice, ManaCost.Parse($"{{{count + 1}}}"), sources).Should().BeTrue();
        resolver.SourcesPay(game.Alice, ManaCost.Parse($"{{{count + 2}}}"), sources).Should().BeFalse();

        output.WriteLine($"named: {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().BeLessThanOrEqualTo(8 * count);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void ThePromptsList_NamesEveryFilter_WithinTheBound(int count)
    {
        using var game = new TestGame();
        var sources = Place(game, "Wastes").Concat(Place(game, "Dimir Signet", count)).ToList();
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        ManaPaymentResolver.ResetSearchStates();
        var options = resolver.OptionsFor(game.Alice, ManaCost.Parse($"{{{count + 1}}}"), null, null, autoAvailable: true);

        output.WriteLine($"list: {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        options.Sources.Select(s => s.Source).Should().BeEquivalentTo(sources);
        // The list asks once through each source, each a search of the group.
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().BeLessThanOrEqualTo((count + 1L) * (count + 2));
    }

    // Triggered production tells two of a name apart (CR 605.1b): Overgrowth
    // is on the last one, so only it makes the {G}{G}.
    [Fact]
    public void AnEnchantedFilter_IsNotGroupedWithTheOthers()
    {
        using var game = new TestGame();
        var wastes = Place(game, "Wastes")[0];
        var filters = Place(game, "Darkwater Catacombs", 4);
        ((Permanent)game.Enter(game.Alice, "Overgrowth")).AttachTo(filters[3]);

        var (payment, _) = Select(game, "{G}{G}{U}{B}");

        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().Equal(wastes, filters[3]);
    }

    // CR 106.6: restricted mana that may pay an ability of a land, not of an
    // artifact, feeds only the second of two sources alike but for their type.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void SourcesARestrictionTellsApart_AreNotGrouped(bool named, bool oncePerTurn)
    {
        using var game = new TestGame();
        var restriction = new SpendRestriction("abilities of lands", _ => false,
            spend => spend.AbilitySource?.CardTypes.Contains(CardType.Land) == true);
        var feeder = game.Enter(game.Alice, new Land("Restricted Feeder"));
        // Even a source that cannot join a group can distinguish two filters.
        feeder.AddAbility(new ManaAbility(feeder, game.Alice, ManaCost.Parse("C"), null, restriction)
            { OnceEachTurnLine = oncePerTurn ? "Restricted mana" : null });
        var artifact = Filter(game, new Artifact("Test Prism", "{3}"));
        var land = Filter(game, new Land("Test Prism"));
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        if (named)
        {
            resolver.SourcesPay(game.Alice, ManaCost.Parse("{U}{B}"), [feeder, land]).Should().BeTrue();
            resolver.SourcesPay(game.Alice, ManaCost.Parse("{U}{B}"), [feeder, artifact]).Should().BeFalse();
            return;
        }
        using (ManaPaymentResolver.WithoutGrouping())
            Select(game, "{U}{B}").Payment!.Steps!.Select(step => step.Source).Should().Equal(feeder, land);
        var (payment, _) = Select(game, "{U}{B}");

        payment.Should().NotBeNull();
        payment!.Steps!.Select(step => step.Source).Should().Equal(feeder, land);
    }

    // The first prism must remain untapped for another part of the cost
    // (CR 601.2g-h), or only the second can produce snow mana (CR 107.4h).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheSecondPrismCanPayAlone(bool snow)
    {
        using var game = new TestGame();
        game.AddMana(game.Alice, "C");
        var artifact = Filter(game, new Artifact("Test Prism", "{3}"));
        var other = new Land("Test Prism");
        if (snow) other.AddSupertype(CardSupertype.Snow);
        var land = Filter(game, other);
        var spend = snow ? ManaSpendContext.None
            : ManaSpendContext.None.Reserving([new TapAnotherUntappedArtifactCost()], game.Alice);
        var cost = ManaCost.Parse(snow ? "{S}{B}" : "{U}{B}");
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        void Check()
        {
            resolver.TryAutoSelectSources(game.Alice, cost, out var answer, exclude: null, spend).Should().BeTrue();
            answer.Steps!.Select(step => step.Source).Should().Equal(land);
        }
        using (ManaPaymentResolver.WithoutGrouping()) Check();
        Check();
        ((Permanent)artifact).IsTapped.Should().BeFalse();
    }

    // Only a later price names green. The first choice leaves just as much
    // mana floating, but it cannot feed that price (CR 107.4b, 601.2g).
    [Fact]
    public void AColourNamedOnlyByAnotherFilter_IsKeptApart()
    {
        using var game = new TestGame();
        game.AddMana(game.Alice, "C");
        var lens = (Permanent)game.Enter(game.Alice, new Land("Lens"));
        foreach (var color in new[] { "R", "G" })
            lens.AddAbility(ManaAbility.ForManaAndTap(lens, game.Alice, ManaCost.Parse(color), ManaCost.Parse("1")));
        var prism = (Permanent)game.Enter(game.Alice, new Land("Prism"));
        prism.AddAbility(ManaAbility.ForManaAndTap(prism, game.Alice, ManaCost.Parse("UU"), ManaCost.Parse("G")));

        var (payment, _) = Select(game, "{U}{U}");

        payment!.Steps!.Select(step => step.Source).Should().Equal(lens, prism);
        payment.Steps![0].ManaGenerated.Green.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameNameAndOutput_DoNotMakeAPainlessTapInterchangeableWithAPricedOne(bool damage)
    {
        using var game = new TestGame(alice: new(Life: 1));
        var costly = (Permanent)game.Enter(game.Alice, new Land("Test Feeder"));
        var safe = (Permanent)game.Enter(game.Alice, new Land("Test Feeder"));
        var filter = (Permanent)game.Enter(game.Alice, new Land("Test Filter"));
        var blue = ManaCost.Parse("U");
        var price = damage ? ManaAbilityCosts.DealsDamage(1) : ManaAbilityCosts.PayLife(1);
        var costlyMana = new ManaAbility(costly, game.Alice, blue, canActivateCheck: null, price);
        var safeMana = new ManaAbility(safe, game.Alice, blue);
        var filterMana = ManaAbility.ForManaAndTap(filter, game.Alice, ManaCost.Parse("BB"), blue);
        IReadOnlyList<IReadOnlyList<IManaAbility>> options = [[costlyMana], [safeMana], [filterMana]];
        var cost = ManaCost.Parse("{B}{B}");

        // Give the ordered search both feeders at once, with the last life kept for auto-pay.
        using var ordered = ManaPaymentResolver.WithoutPlainPhase();
        game.Alice.LifeTotal.Should().Be(1);
        costlyMana.ExtraCost.Should().NotBeNull();
        IEnumerable<object>? Sources() => ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, options, cost,
            spend: null, everySource: false, required: -1, manual: false, keepLastLife: true, reservedLife: 0)
            ?.Select(step => step.Source);

        using (ManaPaymentResolver.WithoutGrouping())
            Sources().Should().Equal(safe, filter);
        ManaPaymentResolver.ResetSearchStates();
        Sources().Should().Equal(safe, filter);
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().BeGreaterThan(0);
    }

    // A bot's own selection, which may sacrifice, groups them too.
    [Fact]
    public void ABotsSelection_IsAnsweredWithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Wastes");
        Place(game, "Dimir Signet", 50);
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        ManaPaymentResolver.ResetSearchStates();
        resolver.SelectSourcesAllowing(game.Alice, ManaCost.Parse("{52}"), _ => true).Should().BeNull();
        resolver.SelectSourcesAllowing(game.Alice, ManaCost.Parse("{51}"), _ => true).Should().HaveCount(51);

        ManaPaymentResolver.OrderedSearchStatesTotal.Should().BeLessThanOrEqualTo(3 * 50);
    }

    private static ICard Filter(TestGame game, Card card)
    {
        var placed = (Permanent)game.Enter(game.Alice, card);
        placed.AddAbility(ManaAbility.ForManaAndTap(placed, game.Alice, ManaCost.Parse("UB"), ManaCost.Parse("1")));
        return placed;
    }
}
