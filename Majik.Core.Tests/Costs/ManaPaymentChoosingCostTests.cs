using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class ManaPaymentChoosingCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Springleaf Drum")]
    [InlineData("Holdout Settlement")]
    [InlineData("Phyrexian Tower")]
    [InlineData("Phyrexian Altar")]
    [InlineData("Arena of Glory")]
    public void AChoosingSourceBesideDifferentGrantedTapsStaysWithinTheSearchCap(string source)
    {
        foreach (var count in new[] { 5, 10, 20, 40 })
        {
            // The pool scan uses ten creatures. Larger boards are allowed
            // linear growth as the search can use more members of a class.
            var cap = count <= 10 ? 1_500 : 4_000;
            using var game = Board(source, count, cap);
            var payable = "{U}{B}{R}" + string.Concat(Enumerable.Repeat("{G}", count));
            Check(game, source, count, payable, true, cap);
            Check(game, source, count, "{" + (3 * count) + "}{W}", false, cap);
        }
    }

    [Theory]
    [InlineData("Urza, Lord High Artificer", "{U}{U}{U}{U}{U}{U}{U}{U}{U}{U}", "{U}{U}{W}")]
    [InlineData("Heritage Druid", "{G}{G}{G}{G}{G}{G}{G}{G}{G}", "{G}{G}{W}")]
    public void RepeatableTapCostsUseAGroupOfDistinctPermanents(string outlet, string payable, string unpayable)
    {
        const int cap = 1_500;
        using var game = new TestGame(orderedManaSearchStateLimit: cap);
        Ready(game, outlet);
        for (var i = 0; i < 10; i++)
        {
            var creature = CreatureAt(game, i);
            creature.AddCardType(CardType.Artifact);
            creature.AddSubtype(CardSubtype.Elf);
        }
        Check(game, outlet, 10, payable, true, cap);
        Check(game, outlet, 10, unpayable, false, cap);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(15)]
    public void AnAltarConsumesAtMostOneCreaturePerMana(int count)
    {
        const int cap = 5_000;
        using var game = new TestGame(orderedManaSearchStateLimit: cap);
        Ready(game, "Phyrexian Altar");
        for (var i = 0; i < count; i++) CreatureAt(game, i);
        Check(game, "Phyrexian Altar", count, $"{{{count - 1}}}{{W}}", true, cap);
        Check(game, "Phyrexian Altar", count, $"{{{count}}}{{W}}", false, cap);
    }

    [Theory]
    [InlineData(18795)]
    [InlineData(18796)]
    [InlineData(18797)]
    [InlineData(18798)]
    public void GroupedChoicesAgreeWithSearchingEachCard(int seed)
    {
        const int cases = 512;
        var random = new System.Random(seed);
        string[] outlets = ["Phyrexian Altar", "Skirk Prospector", "Urza, Lord High Artificer",
            "Springleaf Drum", "Phyrexian Tower", "Heritage Druid"];
        string[] symbols = ["{B}{B}", "{G}{G}", "{G}{W}", "{2}", "{3}", "{2}{R}", "{1}{U}", "{S}{R}", "{G/U}{G}"];
        var paid = 0;
        var problems = new List<string>();
        for (var i = 0; i < cases; i++)
        {
            using var game = new TestGame(seed: seed + i);
            var source = outlets[i % outlets.Length];
            Ready(game, source);
            if (random.Next(2) == 0) Ready(game, "Citanul Hierophants");
            if (random.Next(3) == 0) Ready(game, "Rakdos Signet");
            var count = random.Next(1, 4);
            for (var j = 0; j < count; j++)
            {
                var creature = CreatureAt(game, j);
                if (random.Next(3) == 0) creature.AddSubtype(CardSubtype.Goblin);
                if (random.Next(3) == 0) creature.AddSubtype(CardSubtype.Elf);
                if (random.Next(3) == 0) creature.AddCardType(CardType.Artifact);
                if (random.Next(4) == 0) creature.Tap();
                if (random.Next(4) == 0) creature.HasSummoningSickness = true;
            }
            if (random.Next(4) == 0) game.AddMana(game.Alice, "{G}");
            var cost = ManaCost.Parse(symbols[random.Next(symbols.Length)]);
            var options = Options(game, cost);
            List<IManaAbility>? expected;
            using (ManaPaymentResolver.WithoutGrouping()) expected = Search(game, options, cost);
            var actual = Search(game, options, cost);
            if (expected is not null) paid++;
            if (expected?.Count != actual?.Count)
                problems.Add($"{seed}/{i}, {source}, {cost}: expected {expected?.Count}, found {actual?.Count}");
        }
        output.WriteLine($"{seed}: {paid} payable and {cases - paid} unpayable boards");
        paid.Should().BeInRange(1, cases - 1);
        problems.Should().BeEmpty();
    }

    /// <summary>CR 601.2g-h. A payment that exists is found however early the search for the best one stops:
    /// the plan is then the one the offer's question finds, so a spell that is offered can be paid.</summary>
    [Theory]
    [InlineData("{7}")]
    [InlineData("{9}")]
    [InlineData("{10}")]
    public void AtTheLimitAnyLegalPaymentStandsInForTheBestOne(string symbols)
    {
        var stopped = 0;
        foreach (var limit in new[] { 10, 12, 15, 25, 50, 200, 1_000 })
        {
            using var game = new TestGame(orderedManaSearchStateLimit: limit);
            foreach (var name in new[] { "Worn Powerstone", "Bloom Tender", "Phyrexian Altar", "Signal Pest", "Citanul Hierophants",
                "Grizzly Bears", "Grizzly Bears", "Grizzly Bears" })
                Ready(game, name);
            using var faults = EngineDiagnostics.Collect();
            var cost = ManaCost.Parse(symbols);
            var options = Options(game, cost);
            var offered = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false, anyWitness: true);
            if (offered is null) continue;
            faults.Faults.Should().BeEmpty();
            var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);
            plan.Should().NotBeNull($"the offer found a payment within {limit} states");
            if (faults.Faults.Count > 0) stopped++;
            Carries(game, plan!, cost).Should().BeTrue();
        }
        stopped.Should().BePositive("some limits stop the search for the best payment");
    }

    /// <summary>The grouped search against every order of every activation over the exact cards and mana, with
    /// no grouping, bound or preference (CR 601.2g, 605.3a).</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ChoosingCostsAgreeWithEveryOrderOfActivations(bool counted, bool commanderMaximum)
    {
        string[] outlets = ["Phyrexian Altar", "Skirk Prospector", "Springleaf Drum", "Phyrexian Tower", "Heritage Druid",
            "Holdout Settlement", "Arena of Glory"];
        string[] others = ["Citanul Hierophants", "Rakdos Signet", "Graven Cairns", "Unknown Shores", "Fellwar Stone", "Reflecting Pool",
            "Hushwood Verge", "Snow-Covered Forest", "Swamp", "Cavern of Souls", "Elvish Archdruid", "Llanowar Elves"];
        string[] symbols = ["{B}{B}", "{G}{W}", "{3}", "{2}{R}", "{1}{U}", "{S}{R}", "{G/U}{G}", "{B}{R}{G}", "{W}{W}", "{4}", "{3}{B}{B}"];
        var random = new System.Random(358591098);
        var paid = 0;
        var problems = new List<string>();
        var cases = commanderMaximum ? 112 : counted ? 2_400 : 400;
        string[] commanderOutlets = ["Phyrexian Altar", "Phyrexian Tower", "Skirk Prospector"];
        int? stateLimit = commanderMaximum ? 1_024 : null;
        for (var i = 0; i < cases; i++)
        {
            using var game = counted || commanderMaximum && i % 2 == 0
                ? new TestGame(carol: new(), dave: new(), seed: i, orderedManaSearchStateLimit: stateLimit)
                : new TestGame(seed: i, orderedManaSearchStateLimit: stateLimit);
            using var faults = commanderMaximum ? EngineDiagnostics.Collect() : null;
            if (counted)
            {
                var attacker = CreatureAt(game, 4);
                foreach (var opponent in game.Players.Skip(1).Take(i % 4))
                    game.Services.TurnState.RecordAttackerDeclared(game.Alice.Id, attacker.Ref, opponent.Id);
                var source = CardDefinition.Artifact("Two tap abilities", "{2}{R}")
                    .WithAbility(new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}")))
                    .WithAbility(new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())))
                    .Build();
                game.Place(game.Alice, DefinitionBuild.Build(source, game.Alice));
            }
            if (commanderMaximum)
            {
                GreatestManaValuePaymentTests.Chair(game);
                GreatestManaValuePaymentTests.Commander(game, i % 7 == 0 ? "{1}{G}" : "{3}{G}");
                if (i % 2 == 0)
                    GreatestManaValuePaymentTests.Commander(game, i % 4 == 0 ? "{3}{U}" : "{4}{U}");
            }
            // Sample each attack count beside both ordinary sources and costs that choose objects.
            // Keep the boards small enough to enumerate every order in the independent search.
            List<string> names = commanderMaximum
                ? (i % 4 == 0 ? [] : [commanderOutlets[i % commanderOutlets.Length]])
                : !counted || i / 4 % 4 == 0 ? [outlets[i % outlets.Length]] : [];
            if (!commanderMaximum)
            {
                if (!counted && random.Next(3) == 0) names.Add(outlets[random.Next(outlets.Length)]);
                for (var n = counted ? random.Next(1, 3) : random.Next(4); n > 0; n--)
                    names.Add(others[random.Next(others.Length)]);
            }
            foreach (var name in names) Ready(game, name);
            for (var j = random.Next(1, counted || commanderMaximum ? 3 : 4); j > 0; j--)
            {
                var creature = CreatureAt(game, j);
                if (random.Next(3) == 0) creature.AddSubtype(CardSubtype.Goblin);
                if (random.Next(3) == 0) creature.AddSubtype(CardSubtype.Elf);
                if (random.Next(4) == 0) creature.HasSummoningSickness = true;
                if (random.Next(5) == 0) creature.Tap();
                if (random.Next(4) == 0) creature.AddAbility(new ManaAbility(creature, game.Alice, ManaCost.Parse("{R}")));
            }
            if (random.Next(4) == 0) game.AddMana(game.Alice, "{G}");
            var cost = ManaCost.Parse(commanderMaximum && i % 2 == 0
                ? (i % 4 == 0 ? "{W}{W}{W}{W}{W}{W}" : "{R}{R}{R}{R}{B}{B}")
                : symbols[random.Next(symbols.Length)]);
            var options = Options(game, cost);
            var exists = EveryOrderPays(game, options, cost);
            if (exists) paid++;
            var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);
            var offered = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false, anyWitness: true);
            if ((plan is not null) != exists || (offered is not null) != exists || plan is not null && !Carries(game, plan, cost))
                problems.Add($"{i} {cost} [{string.Join(", ", names)}]: exists {exists}, plan {plan?.Count}, offer {offered?.Count}");
            if (faults?.Faults.Count > 0)
                problems.Add($"{i} {cost}: the ordered search reached its limit");
        }
        output.WriteLine($"{paid} payable and {cases - paid} unpayable boards");
        var minimum = commanderMaximum ? 10 : 50;
        paid.Should().BeInRange(minimum, cases - minimum);
        problems.Should().BeEmpty();
    }

    [Fact]
    public void ACreatureCanTapFirstAndThenBeSacrificedInPreferenceOrder()
    {
        using var game = new TestGame();
        var outlet = Ready(game, "Phyrexian Altar");
        var first = CreatureAt(game, 0);
        var second = CreatureAt(game, 1);
        foreach (var creature in new[] { first, second })
            creature.AddAbility(new ManaAbility(creature, game.Alice, ManaCost.Parse("{G}")));

        var cost = ManaCost.Parse("{G}{G}{W}{W}");
        var options = Options(game, cost);
        List<IManaAbility>? expected;
        using (ManaPaymentResolver.WithoutGrouping()) expected = Search(game, options, cost);
        var actual = Search(game, options, cost);
        actual.Should().NotBeNull().And.HaveCount(4);
        actual!.Select(step => step.Source).Should().Equal(expected!.Select(step => step.Source));
        var sacrifices = actual.Where(step => ReferenceEquals(step.Source, outlet)).Cast<ProjectedManaAbility>().ToArray();
        sacrifices.SelectMany(step => step.CostObjects!).Should().Equal(
            expected!.Where(step => ReferenceEquals(step.Source, outlet)).Cast<ProjectedManaAbility>().SelectMany(step => step.CostObjects!));
        foreach (var sacrifice in sacrifices)
            actual.Take(actual.IndexOf(sacrifice)).Should().Contain(step => ReferenceEquals(step.Source, sacrifice.CostObjects!.Single()));
    }

    [Fact]
    public void TheSpellCanKeepItsOwnCreatureForAnAdditionalCost()
    {
        using var game = new TestGame();
        Ready(game, "Phyrexian Tower");
        var reserved = CreatureAt(game, 0);
        var other = CreatureAt(game, 1);
        var cost = ManaCost.Parse("{B}{B}");
        var spend = ManaSpendContext.None.Taking([reserved]);
        var plan = Search(game, Options(game, cost), cost, spend);
        plan.Should().ContainSingle().Which.Should().BeOfType<ProjectedManaAbility>()
            .Which.CostObjects.Should().Equal(other);
    }

    [Fact]
    public async Task ExhaustingTheSearchReportsTheBoardAndAllowsOnlyARemoteSeatToProceed()
    {
        using var game = Board("Phyrexian Tower", 3, 0);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        using var faults = EngineDiagnostics.Collect();
        var cost = ManaCost.Parse("{B}{B}");
        var context = PaymentContext.For(game.Alice);
        var mana = new ManaAvailability(context);
        mana.CanPayOrAnnounceManually(cost, ManaSpendContext.None).Should().BeFalse();
        faults.Faults.Should().ContainSingle().Which.Context.Should()
            .Contain("Phyrexian Tower").And.Contain("{B}{B}").And.NotContain("Lightning Bolt");
        game.Services.Decisions.Seat(game.Alice, new Majik.Core.Decisions.AgentDecider(new Majik.Core.Players.Agents.ScriptedAgent()),
            Majik.Core.Decisions.SeatKind.Remote);
        mana.CanPayOrAnnounceManually(cost, ManaSpendContext.None).Should().BeTrue();

        var total = TotalCost.OfMana(cost, ManaSpendContext.None);
        Payment.IsPayable(total, context).Should().BeTrue("the remote seat can supply a payment after a cutoff");
        var request = new PaymentRequest(total, context, null) { UnpayableGoesToPayment = true };
        request.Check(PaymentAnswer.Proposed)!.Kind.Should().Be(ManaPaymentProblemKind.NeedsChoice);
        request.Options.AutoPayUnavailable!.Text.Should().Contain("Choose mana abilities");
        var tower = request.Abilities.Single(offer => offer.Source.Name == "Phyrexian Tower" && offer.Makes.Count == 2);
        var kept = game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Creature 0");
        var chosen = game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Creature 2");
        var plan = request.PlanWith([tower.Use with { CostObjects = [chosen] }]);
        request.Check(PaymentAnswer.Of(plan)).Should().BeNull();
        plan.Activations.Single().CostObjects.Should().Equal(chosen);

        (await Payment.ExecuteAsync(request.Cost, plan, context, game.Context())).Paid.Should().BeTrue();
        chosen.Zone.Should().Be(ZoneType.Graveyard);
        kept.Zone.Should().Be(ZoneType.Battlefield);
        faults.Faults.Should().ContainSingle();
    }

    [Theory]
    [InlineData(0, 20, true)]
    [InlineData(0, 1, false)]
    public void AStoppedManaSplitDoesNotHideALaterLifeSplit(int limit, int life, bool payable)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: limit);
        Ready(game, "Phyrexian Altar");
        CreatureAt(game, 0);
        game.Alice.SetLifeTotal(life);
        var context = PaymentContext.For(game.Alice);
        var cost = TotalCost.OfMana(ManaCost.Parse("{B/P}"), ManaSpendContext.None);
        Payment.IsPayable(cost, context).Should().Be(payable);
    }

    [Fact]
    public void AOneStateBudgetLeavesTheStateForTheLaterPhyrexianSplit()
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 1);
        Ready(game, "Phyrexian Altar");
        CreatureAt(game, 0);
        CreatureAt(game, 1);
        var mana = new ManaAvailability(PaymentContext.For(game.Alice));

        mana.CanPayWithAnySource(ManaCost.Parse("{B/P}{B}"), ManaSpendContext.None).Should().Be(ManaAffordability.Payable);
    }

    [Theory]
    [InlineData(5, false, ManaAffordability.Payable)]
    [InlineData(4, true, ManaAffordability.Stopped)]
    public void AStoppedMixedPhyrexianSplitPreservesTheLastLifePolicy(int life, bool keepLast, ManaAffordability expected)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 0);
        Ready(game, "Phyrexian Altar");
        CreatureAt(game, 0);
        game.Alice.SetLifeTotal(life);
        game.Alice.NeverPaysLastLifeForMana = keepLast;
        var mana = new ManaAvailability(PaymentContext.For(game.Alice));

        mana.CanPayWithAnySource(ManaCost.Parse("{B/P}{R/P}"), ManaSpendContext.None).Should().Be(expected);
    }

    [Theory]
    [InlineData(3, ManaAffordability.Impossible)]
    [InlineData(4, ManaAffordability.Payable)]
    public void LifeReservedForAPipCannotAlsoFundTheManaSource(int life, ManaAffordability expected)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 0);
        Ready(game, "Mana Confluence");
        game.Alice.SetLifeTotal(life);
        game.Alice.NeverPaysLastLifeForMana = true;
        var mana = new ManaAvailability(PaymentContext.For(game.Alice));

        mana.CanPayWithAnySource(ManaCost.Parse("{B/P}{R}"), ManaSpendContext.None).Should().Be(expected);
    }

    [Fact]
    public async Task ABotBacksOutWhenAStoppedSearchLeavesNoPermittedPayment()
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 0);
        var forest = Ready(game, "Forest");
        var filter = Ready(game, "Unknown Shores");
        game.Alice.PaysManaAsABot = true;
        var context = PaymentContext.For(game.Alice);
        var total = TotalCost.OfMana(ManaCost.Parse("{U}"), ManaSpendContext.None);
        var request = new PaymentRequest(total, context, null) { UnpayableGoesToPayment = true };
        var bot = new Majik.Core.Players.Agents.HeuristicBotAgent();

        (await bot.ChoosePaymentAsync(game.Context(), request)).IsCancelled.Should().BeTrue();
        request.Affordability.Should().Be(ManaAffordability.Stopped);
        forest.IsTapped.Should().BeFalse();
        filter.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task AnAutomatedSeatPassesAfterBackingOutOfSuspending()
    {
        using var game = new TestGame();
        var mountain = Ready(game, "Mountain");
        var bolt = game.Place(game.Alice, "Rift Bolt", ZoneType.Hand);
        var suspend = new Majik.Core.Players.Agents.PriorityAction.CastSpell(bolt, [],
            AlternativeCost: PrintedCastCosts.Suspend(bolt));
        var script = game.Script(game.Alice);
        var asked = 0;
        for (var i = 0; i < 2; i++)
        {
            script.QueuePriority(suspend);
            script.QueueMana(request =>
            {
                asked++;
                return PaymentAnswer.Cancelled;
            });
        }

        game.SetTurn(game.Alice);
        await game.ResolveAsync();

        asked.Should().Be(1);
        bolt.Zone.Should().Be(ZoneType.Hand);
        mountain.IsTapped.Should().BeFalse();
    }

    // The automated seat would take the offer, back out and lose its priority.
    [Fact]
    public async Task AnAutomatedSeatIsNotOfferedASuspendWhoseSearchStopped()
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 0);
        Ready(game, "Forest");
        Ready(game, "Unknown Shores");
        var bolt = game.Place(game.Alice, "Rift Bolt", ZoneType.Hand);
        var suspend = PrintedCastCosts.Suspend(bolt);
        var script = game.Script(game.Alice);
        var asked = 0;
        script.QueuePriority(new Majik.Core.Players.Agents.PriorityAction.CastSpell(bolt, [], AlternativeCost: suspend));
        script.QueueMana(_ =>
        {
            asked++;
            return PaymentAnswer.Cancelled;
        });
        game.SetTurn(game.Alice);

        new Majik.Core.Game.Offering.OfferDryRun(game.Context(), game.Services.Effects).WhyNotCast(bolt, suspend, null)
            .Should().Contain("reached its limit");
        await game.ResolveAsync();

        asked.Should().Be(0);
        bolt.Zone.Should().Be(ZoneType.Hand);
    }

    // The plan's own activations, objects and mana, one after the other.
    private static bool Carries(TestGame game, List<IManaAbility> plan, ManaCost cost)
    {
        var state = ManaPaymentState.Start(game.Alice);
        foreach (var step in plan)
        {
            var projected = step as ProjectedManaAbility;
            var next = state.Advance(step, null, mana: projected?.ActivationPayment, objects: projected?.CostObjects)
                .Select(advanced => advanced.After).FirstOrDefault();
            if (next is null) return false;
            state = next;
        }
        return state.Pool.CanPay(cost) && state.CanFinish(null);
    }

    private static bool EveryOrderPays(TestGame game, IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaCost cost)
    {
        var ids = new Dictionary<ICard, int>(ReferenceEqualityComparer.Instance);
        string Ids(IEnumerable<ICard> cards) => string.Join(",", cards.Select(card =>
            ids.TryGetValue(card, out var id) ? id : ids[card] = ids.Count).Order());
        string Key(ManaPaymentState state) => $"{Ids(state.Tapped)}|{Ids(state.Unavailable)}|{state.HasPaidResource}|"
            + string.Join(",", state.Pool.Units.Select(unit => $"{unit.Color}{unit.Snow}{unit.Restriction is null}").Order());
        var open = new Queue<ManaPaymentState>([ManaPaymentState.Start(game.Alice)]);
        var seen = new HashSet<string> { Key(open.Peek()) };
        while (open.TryDequeue(out var state))
        {
            if (state.Pool.CanPay(cost)) return true;
            foreach (var ability in options.SelectMany(group => group))
                foreach (var (_, after) in state.Advance(ability, null, demand: cost.MaximumManaPayment))
                    if (seen.Add(Key(after))) open.Enqueue(after);
        }
        return false;
    }

    private void Check(TestGame game, string source, int count, string symbols, bool payable, int cap)
    {
        var cost = ManaCost.Parse(symbols);
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var plan = Search(game, Options(game, cost), cost);
        var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
        output.WriteLine($"{source}, {count} creatures, {cost}: {states} states");
        states.Should().BeLessThan(cap);
        (plan is not null).Should().Be(payable);
    }

    private static TestGame Board(string source, int count, int? stateLimit = null)
    {
        var game = new TestGame(orderedManaSearchStateLimit: stateLimit);
        foreach (var name in new[] { "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns", source })
            Ready(game, name);
        game.Place(game.Bob, "Island");
        for (var i = 0; i < count; i++)
            CreatureAt(game, i);
        return game;
    }

    private static Permanent Ready(TestGame game, string name)
    {
        var card = (Permanent)game.Place(game.Alice, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static Creature CreatureAt(TestGame game, int i)
    {
        var creature = game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", 1 + i, 2 + i % 3));
        creature.ClearSummoningSickness();
        return creature;
    }

    private static List<IManaAbility>? Search(TestGame game, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        ManaCost cost, ManaSpendContext? spend = null) =>
        ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, options, cost, spend,
            everySource: false, required: -1, manual: false, keepLastLife: false, reservedLife: 0);

    private static IReadOnlyList<IReadOnlyList<IManaAbility>> Options(TestGame game, ManaCost cost)
    {
        var payer = game.Alice;
        var search = PaymentContext.For(payer).Search;
        return Payment.ManaSources(payer).Select(card => search.ManualAbilities(payer, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
    }
}
