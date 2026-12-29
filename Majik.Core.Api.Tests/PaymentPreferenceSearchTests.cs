using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

public sealed class PaymentPreferenceSearchTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(60)]
    public void AConvergeProposalSharesThePromptBudget(int sources)
    {
        using var game = new TestGame();
        PutLands(game, sources);
        var card = game.Place(game.Alice, "Painful Truths", ZoneType.Hand);
        var context = PaymentContext.For(game.Alice);
        var cost = TotalCost.ForCast(card, game.Alice, game.Players);
        var baseline = Read(discoverPreference: false);
        var preferred = Read(discoverPreference: true);

        preferred.Plan.Activations.Length.Should().Be(baseline.Plan.Activations.Length);
        preferred.Plan.Assignments.Select(assignment => assignment.Unit.Color).Distinct().Should().HaveCount(3);
        Payment.Validate(cost, preferred.Plan, context).IsValid.Should().BeTrue();
        preferred.States.Should().BeLessThanOrEqualTo(6_000);

        var bytes = AllocationMeasurement.MeasurePairedBytes(
            () => Read(discoverPreference: false), () => Read(discoverPreference: true));
        output.WriteLine($"{sources} sources: {baseline.States} -> {preferred.States} states, "
            + $"{bytes.Baseline.ObservedBytes} -> {bytes.Candidate.ObservedBytes} bytes");

        (PaymentPlan Plan, long States) Read(bool discoverPreference)
        {
            ManaPaymentResolver.ResetSearchStates();
            var budget = new ManaPaymentResolver.SearchLimitStatus(new());
            var plan = discoverPreference ? Payment.Propose(cost, context, budget, out _)
                : Payment.Propose(cost, context, budget, out _, preference: null);
            return (plan!, ManaPaymentResolver.SearchStatesTotal);
        }
    }

    [Fact]
    public void OrdinaryPaymentsRetainTheSamePlansStatesAndAllocations()
    {
        using var game = new TestGame();
        PutLands(game, 8);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Mountain");
        var context = PaymentContext.For(game.Alice);
        var costs = new[] { "Grizzly Bears", "Counterspell", "Lightning Bolt", "Spectral Procession" }
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand))
            .Select(card => TotalCost.ForCast(card, game.Alice, game.Players)).ToArray();

        var control = Read(discoverPreference: false);
        var candidate = Read(discoverPreference: true);
        candidate.States.Should().Be(control.States);
        for (var i = 0; i < costs.Length; i++)
        {
            control.Plans[i].Should().NotBeNull("{0} has enough mana to pay", costs[i].What);
            candidate.Plans[i].Should().NotBeNull();
            candidate.Plans[i].Activations.Should().Equal(control.Plans[i].Activations);
            candidate.Plans[i].Assignments.Should().Equal(control.Plans[i].Assignments);
        }

        var bytes = AllocationMeasurement.MeasurePairedBytes(
            () => Read(discoverPreference: false), () => Read(discoverPreference: true));
        bytes.Candidate.AtMost(bytes.Baseline.ForGrowthBaseline());
        output.WriteLine($"Ordinary corpus: {candidate.States} states and {bytes.Candidate.ObservedBytes} bytes");

        (PaymentPlan[] Plans, long States) Read(bool discoverPreference)
        {
            ManaPaymentResolver.ResetSearchStates();
            var plans = costs.Select(cost => discoverPreference ? Payment.Propose(cost, context)
                : Payment.Propose(cost, context, null, out _, preference: null)).ToArray();
            return (plans.Select(plan => plan!).ToArray(), ManaPaymentResolver.SearchStatesTotal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ColorPreferenceRespectsHybridAndTheObjectsPayingPartOfTheTotal(bool convoke)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
        var card = game.Place(game.Alice, "Engineered Explosives", ZoneType.Hand);
        var source = (Permanent)game.Place(game.Alice, convoke ? "Birds of Paradise" : "Sol Ring");
        source.ClearSummoningSickness();
        var spend = ManaSpendContext.ForProspectiveCast(card, game.Alice);
        var total = TotalCost.OfMana(ManaCost.Parse("{3}{G/U}"), spend, card);
        IPaysPartOfTotal part = convoke ? new ConvokeAdditionalCost(card, [source])
            : new ImproviseAdditionalCost(card, [source]);
        var remainder = total.PaidWith([part]);
        var context = PaymentContext.For(game.Alice);

        var plan = Payment.Propose(remainder, context)!;

        plan.Activations.Should().NotContain(use => use.Source == source.Ref);
        plan.Assignments.Should().HaveCount(3);
        plan.Assignments.Select(assignment => assignment.Unit.Color).Distinct().Should().HaveCount(3);
        Payment.Validate(remainder, plan, context).IsValid.Should().BeTrue();
    }

    private static void PutLands(TestGame game, int count)
    {
        for (var i = 0; i < count - 2; i++) game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
    }
}
