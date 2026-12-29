using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// CR 601.2g, 605.3a, 613 — a payment that reads the board counts equal
/// self-sacrificing tokens, and never two that something on the board could
/// tell apart.
/// </summary>
public sealed class ManaPaymentExchangeableTokenTests
{
    private static readonly ObjectFilter Ferocious = ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4);

    private static Permanent[] Treasures(TestGame game, int count) => Enumerable.Range(0, count)
        .Select(_ => (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)).ToArray();

    private static Permanent Attach(TestGame game, string aura, Permanent host)
    {
        var attached = (Permanent)game.Place(game.Alice, aura);
        attached.AttachTo(host);
        return attached;
    }

    private static Land PowerLand(TestGame game, string output, string price)
    {
        var land = new Land("Power Land");
        land.AddAbility(ManaAbility.ForManaAndTap(land, game.Alice, ManaCost.Parse(output), ManaCost.Parse(price),
            ManaRead.Controls(land, Ferocious)));
        return game.Place(game.Alice, land);
    }

    private static (bool Payable, long States) Ask(TestGame game, string cost, bool byIdentity = true)
    {
        using var off = byIdentity ? null : ManaPaymentResolver.WithoutTokenIdentity();
        ManaPaymentResolver.ResetSearchStates();
        var payable = Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse(cost), ManaSpendContext.None), PaymentContext.For(game.Alice));
        return (payable, ManaPaymentResolver.SearchStatesTotal);
    }

    // The Treasure that is the only creature with power 5 has to outlast the
    // land's activation. A count of three would try it first and find nothing.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheTreasureThatIsTheWitnessIsNotOneOfTheOthers(int animated)
    {
        using var game = new TestGame();
        var treasures = Treasures(game, 3);
        foreach (var treasure in treasures) treasure.ClearSummoningSickness();
        Attach(game, "Ensoul Artifact", treasures[animated]);
        treasures[animated].GetEffectivePower().Should().Be(5);
        var land = PowerLand(game, "GGG", "1");

        var request = TestPayments.Request(game.Alice, "2GGG");
        Payment.IsPayable(request.Cost, request.Context).Should().BeTrue();
        // An automatic payment sacrifices nothing unasked, so the player names all four.
        var plan = request.PlanFrom([.. treasures, land]);
        plan.Should().NotBeNull();
        var order = plan!.Activations.Select(step => step.Source).ToList();
        order.IndexOf(land.Ref).Should().BeLessThan(order.IndexOf(treasures[animated].Ref));
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
        treasures.Should().OnlyContain(treasure => treasure.Zone != ZoneType.Battlefield);
    }

    [Fact]
    public void EqualTreasuresAreCounted()
    {
        using var game = MarkBoard(out _);
        var (payable, counted) = Ask(game, "{4}{G}{G}");
        var (before, each) = Ask(game, "{4}{G}{G}", byIdentity: false);
        (payable, before).Should().Be((true, true));
        counted.Should().BeLessThan(each);
    }

    // CR 702.30a. In a game with an echo card every permanent keeps the upkeep it came under control in.
    [Fact]
    public async Task TreasuresAreStillCountedInAGameWithEcho()
    {
        static async Task<(bool, long)> With(string card)
        {
            using var game = new TestGame(new TestSeat(Deck: [card]));
            game.SetTurn(game.Alice);
            await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.Upkeep);
            FillMarkBoard(game);
            return Ask(game, "{4}{G}{G}");
        }

        (await With("Mogg War Marshal")).Should().Be(await With("Grizzly Bears"));
    }

    // CR 613.1f. Each Treasure has the same two grants from the same sources, so which one left says nothing.
    [Theory]
    [InlineData(true, "Goldspan Dragon")]
    [InlineData(true, "Goldspan Dragon", "Goldspan Dragon")]
    // As a bot chooses: the outputs another output of the Treasure covers are not tried.
    [InlineData(false, "Goldspan Dragon")]
    [InlineData(false, "Goldspan Dragon", "Goldspan Dragon")]
    public void TreasuresWithEqualGrantsAreCounted(bool everyOutput, params string[] grantors)
    {
        using var game = MarkBoard(out _);
        Treasures(game, 2);
        foreach (var grantor in grantors) game.Enter(game.Alice, grantor);
        // A choice of sources compares every payment; a yes/no question stops at the first.
        var (sources, counted) = Choose(byIdentity: true);
        var (before, each) = Choose(byIdentity: false);
        sources.Should().NotBeNull();
        sources!.Count(card => card.Name == "Treasure Token").Should().Be(before!.Count(card => card.Name == "Treasure Token"));
        // Fewer outputs leave less to gain: 71 states against 210.
        counted.Should().BeLessThan(everyOutput ? each / 4 : each / 2);

        (IReadOnlyList<ICard>?, long) Choose(bool byIdentity)
        {
            using var off = byIdentity ? null : ManaPaymentResolver.WithoutTokenIdentity();
            using var every = everyOutput ? ManaPaymentResolver.WithCoveredOutputs() : null;
            ManaPaymentResolver.ResetSearchStates();
            var chosen = PaymentContext.For(game.Alice).Search.SelectSourcesAllowing(
                game.Alice, ManaCost.Parse("{9}{G}{G}"), BotManaPolicy.MadeToBeSpent);
            return (chosen, ManaPaymentResolver.SearchStatesTotal);
        }
    }

    // A grant that does not say which source and definition it came from is not exchanged.
    [Fact]
    public void TreasuresWithAGrantThatCannotBeIdentifiedAreSearchedOneByOne()
    {
        using var game = MarkBoard(out _);
        var source = (Permanent)game.Place(game.Alice, new Artifact("Lender", ""));
        game.Services.Effects.Register(AbilityEffects.PermanentsHave(source, ObjectFilter.Is(CardSubtype.Treasure),
            GrantedAbility.Activated("{T}: Add {C}.", bearer => new ManaAbility(bearer, game.Alice, ManaCost.Parse("C")))));

        Ask(game, "{4}{G}{G}").Should().Be(Ask(game, "{4}{G}{G}", byIdentity: false));
    }

    // Two Treasures, a creature whose power counts artifacts, and a source that reads it.
    private static TestGame MarkBoard(out Permanent[] treasures)
    {
        var game = new TestGame();
        treasures = FillMarkBoard(game);
        return game;
    }

    private static Permanent[] FillMarkBoard(TestGame game)
    {
        Attach(game, "All That Glitters", (Permanent)game.Place(game.Alice, "Grizzly Bears"));
        ((Permanent)game.Place(game.Alice, "Whisperer of the Wilds")).ClearSummoningSickness();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Forest");
        return Treasures(game, 2);
    }

    private static ICard[] Sources(TestGame game) => Sources(game.Alice);

    private static ICard[] Sources(Majik.Core.Players.Player payer) => payer.Zones.Battlefield.GetCards()
        .Where(card => card.Name is "Whisperer of the Wilds" or "Forest" or "Treasure Token").ToArray();

    public static TheoryData<string> Marks => new()
    {
        "counter", "damage", "enchanted", "owner", "sick", "pumped", "animated", "held", "chosen", "ability", "trigger",
        "color", "modifier", "exhausted", "untapped before", "control changed", "chose a color",
    };

    [Theory]
    [MemberData(nameof(Marks))]
    public void ATreasureWithSomethingOfItsOwnIsSearchedOnItsOwn(string mark)
    {
        foreach (var marked in new[] { 0, 1 })
        {
            using var game = MarkBoard(out var treasures);
            var token = treasures[marked];
            var effects = game.Services.Effects;
            switch (mark)
            {
                case "counter": CountersService.Add(token, CounterType.Charge); break;
                case "damage": token.LiveState.MarkedDamage = 1; break;
                case "enchanted": Attach(game, "Ensoul Artifact", token); token.ClearSummoningSickness(); break;
                case "owner": token.Owner = game.Bob; break;
                case "sick": token.ClearSummoningSickness(); break;
                case "pumped": effects.Register(PtEffects.BecomesPtUntilEndOfTurn(token, 1, 1)); break;
                case "animated":
                    effects.Register(TypeEffects.AddSubtypeToPermanents(token, ObjectFilter.Is(CardType.Land), CardSubtype.Desert));
                    break;
                case "held":
                    game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(game.Players[1], game.Bob,
                        new EventTriggerCondition<StepStartedEvent>((_, _) => false), About.Objects(token), effects: []));
                    break;
                case "chosen": ((Permanent)game.Place(game.Bob, "Hill Giant")).ChoicesToWrite.Creature = token.Ref; break;
                case "ability": token.AddAbility(new ManaAbility(token, game.Alice, ManaCost.Parse("C"))); break;
                case "trigger":
                    token.AddAbility(new TriggeredAbility(token, game.Alice, new EventTriggerCondition<StepStartedEvent>((_, _) => false)));
                    break;
                case "color": token.SetTokenColors([ManaColor.Green]); break;
                case "modifier": token.DefinePowerToughnessModifier(new PowerToughnessModifier(_ => 0, _ => 0) { PaymentRead = PaymentCharacteristicRead.Life }); break;
                case "exhausted": token.LiveState.ExertedThisTurn = true; break;
                case "untapped before": token.Tap(); token.Untap(); break;
                case "control changed": token.LiveState.ControlChangeCount++; break;
                case "chose a color": token.ChoicesToWrite.Color = ManaColor.Green; break;
            }
            foreach (var cost in new[] { "{4}{G}{G}", "{3}{U}{G}", "{5}{G}{G}" })
            {
                var (payable, states) = Ask(game, cost);
                (payable, states).Should().Be(Ask(game, cost, byIdentity: false), $"{mark} on {marked}, {cost}");
            }
        }
    }

    // Both tokens are green now. One stops being green if the painter leaves, so
    // the layer view alone would call them equal (CR 613.1e, 707.2).
    [Fact]
    public void TokensAlikeOnlyThroughAnEffectAreKeptApart()
    {
        using var game = MarkBoard(out var treasures);
        var painter = game.Place(game.Alice, new Artifact("Painter", ""));
        treasures[0].SetTokenColors([ManaColor.Green]);
        game.Services.Effects.Register(ColorEffects.AddColors(painter,
            Selector.Permanents(ObjectFilter.Is(CardSubtype.Treasure)), [ManaColor.Green]));
        treasures.Should().OnlyContain(token => game.Services.Effects.Compute(token).Colors.SetEquals(new[] { ManaColor.Green }));
        Ask(game, "{4}{G}{G}").Should().Be(Ask(game, "{4}{G}{G}", byIdentity: false));

        treasures[0].SetTokenColors([]);
        Ask(game, "{4}{G}{G}").States.Should().BeLessThan(Ask(game, "{4}{G}{G}", byIdentity: false).States);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEffectOnlyItsOwnCodeUnderstandsKeepsEveryTokenApart(bool onAnOpposingCreature)
    {
        using var game = MarkBoard(out _);
        if (onAnOpposingCreature)
            ((Permanent)game.Place(game.Bob, "Hill Giant")).DefinePowerToughnessModifier(PowerToughnessModifier.Each(_ => 1));
        else game.Services.Effects.Register(new Undeclared());
        Ask(game, "{4}{G}{G}").Should().Be(Ask(game, "{4}{G}{G}", byIdentity: false));
    }

    private sealed class Undeclared : ContinuousEffect
    {
        public override Layer Layer => Layer.PT_Modify;
        public override bool IsActive() => true;
        public override bool AppliesTo(Creature creature) => false;
        public override void Apply(CreatureCharacteristics chars) { }
    }

    // CR 601.2h, 701.21. A Treasure another cost can take has a second use. The
    // seeded boards carry out such plans (ManaPaymentExchangeableTokenDifferentialTests).
    [Fact]
    public void ATreasureAnotherCostCanTakeKeepsItsVerdict()
    {
        using var game = MarkBoard(out _);
        game.Place(game.Alice, "Krark-Clan Ironworks");
        foreach (var amount in Enumerable.Range(3, 9))
            Ask(game, $"{{{amount}}}{{G}}").Payable.Should().Be(Ask(game, $"{{{amount}}}{{G}}", byIdentity: false).Payable);
    }

    // CR 603.2, 605.4a, 614.1a. What else happens as mana is made or a token
    // leaves is the same for each equal token, and happens once for each.
    [Theory]
    [InlineData("Damping Sphere", false)]
    [InlineData("Mirari's Wake", false)]
    [InlineData("Overgrowth", false)]
    [InlineData("Disciple of the Vault", false)]
    [InlineData("Disciple of the Vault", true)]
    [InlineData("Goldspan Dragon", false)]
    public async Task ObserversOfTheTokensKeepTheVerdictAndThePlan(string observer, bool opponent)
    {
        var plans = 0;
        for (var amount = 2; amount < 12; amount++)
        {
            using var game = MarkBoard(out var treasures);
            var placed = (Permanent)game.Enter(opponent ? game.Bob : game.Alice, observer);
            if (observer == "Overgrowth") placed.AttachTo(game.Alice.Zones.Battlefield.GetCards().OfType<Land>().First());
            var request = TestPayments.Request(game.Alice, $"{amount}GG");
            PaymentPlan? each;
            using (ManaPaymentResolver.WithoutTokenIdentity()) each = request.PlanFrom(Sources(game));
            var plan = request.PlanFrom(Sources(game));
            // Sources that cannot pay still give a plan, which the request refuses.
            bool Pays(PaymentPlan? of) => of is not null && request.Check(PaymentAnswer.Of(of)) is null;
            Pays(plan).Should().Be(Pays(each));
            if (!Pays(plan)) continue;
            plans++;
            plan!.Activations.Select(step => step.Source).Should().Equal(each!.Activations.Select(step => step.Source));
            var left = game.Record<CardMovedEvent>();
            (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
            left.Count(moved => treasures.Contains(moved.Card)).Should()
                .Be(treasures.Count(token => token.Zone != ZoneType.Battlefield));
            if (observer == "Disciple of the Vault")
                game.Services.Triggers.PendingCount.Should().Be(treasures.Count(token => token.Zone != ZoneType.Battlefield));
        }
        plans.Should().BePositive();
    }

    // CR 106.6, 601.2g. Every Treasure named is the one sacrificed, and each
    // unit of mana keeps the source that made it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANamedPaymentUsesTheTreasuresNamed(bool signet)
    {
        using var game = MarkBoard(out _);
        var more = Treasures(game, 3);
        var whisperer = game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Whisperer of the Wilds");
        ICard[] named = [whisperer, more[2], more[0], .. signet ? [game.Place(game.Alice, "Gruul Signet")] : Array.Empty<ICard>()];
        var request = TestPayments.Request(game.Alice, signet ? "2RGG" : "2GG");
        var plan = request.PlanFrom(named);
        plan.Should().NotBeNull();
        plan!.Activations.Select(step => step.Source).Should().BeEquivalentTo(named.Select(card => ((Card)card).Ref));
        var receipt = await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context());
        receipt.Paid.Should().BeTrue();
        more.Select(token => token.Zone == ZoneType.Battlefield).Should().Equal(false, true, false);
        receipt.Spent.Select(unit => unit.Source).Should().Contain(((Card)whisperer).Ref);
    }

    // CR 601.2g. The last Treasure supplies the power, so the read goes first.
    [Fact]
    public async Task TheReadThatNeedsEveryTreasureComesBeforeTheFirstLeaves()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Attach(game, "All That Glitters", bear);
        var whisperer = (Permanent)game.Place(game.Alice, "Whisperer of the Wilds");
        whisperer.ClearSummoningSickness();
        var treasures = Treasures(game, 2);
        // 2/2, +3/+3 for the Aura and two Treasures, -1/-1: power 4 needs both Treasures.
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bear, -1, -1));
        bear.GetEffectivePower().Should().Be(4);

        var request = TestPayments.Request(game.Alice, "2GG");
        var plan = request.PlanFrom([.. treasures, whisperer]);
        plan.Should().NotBeNull();
        plan!.Activations[0].Source.Should().Be(whisperer.Ref);
        var reversed = request.PlanWith(plan.Activations.Reverse().ToArray());
        request.Check(PaymentAnswer.Of(reversed)).Should().NotBeNull();
        treasures.Should().OnlyContain(token => token.Zone == ZoneType.Battlefield);
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
    }

    // CR 734.1, 400.7. The plan names the objects, so a copy of the game makes
    // the same one and pays with its own tokens.
    [Fact]
    public async Task ACopyOfTheGameMakesAndPaysTheSamePlan()
    {
        using var game = MarkBoard(out var treasures);
        var request = TestPayments.Request(game.Alice, "4GG");
        var plan = request.PlanFrom(Sources(game))!;
        plan.Activations.Select(step => step.Source).Should().Contain(treasures[0].Ref);
        using (var copy = new GameCopy(game))
        {
            var payer = copy.Game.Players[0];
            var again = TestPayments.Request(payer, "4GG");
            var copied = again.PlanFrom(Sources(copy.Game.Players[0]))!;
            copied.Activations.Select(step => step.Source).Should().Equal(plan.Activations.Select(step => step.Source));
            (await Payment.ExecuteAsync(again.Cost, copied, again.Context)).Paid.Should().BeTrue();
        }
        treasures.Should().OnlyContain(token => token.Zone == ZoneType.Battlefield);
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
    }
}

/// <summary>
/// CR 400.7 — every member of a permanent's state either stops an exchange of
/// two tokens when it is set (<see cref="PermanentState.IsUnmarked"/>) or is
/// compared by the payment. A new member fails here until one of them is true.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ExchangeableTokenStateTests
{
    // Compared in the token's identity instead.
    private static readonly string[] Compared = ["IsTapped", "HasSummoningSickness"];

    [Fact]
    public void EveryMemberOfAPermanentsStateIsAskedAboutOrCompared()
    {
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Hill Giant");
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
        var missed = new List<string>();
        foreach (var field in typeof(PermanentState).GetFields(fields))
        {
            var name = field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name;
            var token = (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
            var state = token.LiveState;
            state.IsUnmarked.Should().BeTrue();
            field.SetValue(state, Another(field.FieldType, field.GetValue(state), host, game));
            if (state.IsUnmarked != Compared.Contains(name)) missed.Add(name);
        }
        missed.Should().BeEmpty("each is part of PermanentState.IsUnmarked, or is compared when tokens are exchanged");
    }

    [Fact]
    public void EveryPartOfAnObjectsStateIsAskedAbout()
    {
        var missed = new List<string>();
        foreach (var field in typeof(ObjectState).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (field.Name == nameof(ObjectState.Permanent)) continue;
            var state = new ObjectState();
            state.IsUnmarked.Should().BeTrue();
            var type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            field.SetValue(state, type == typeof(int) ? 1 : RuntimeHelpers.GetUninitializedObject(type));
            if (state.IsUnmarked) missed.Add(field.Name);
        }
        missed.Should().BeEmpty("each is part of ObjectState.IsUnmarked");
    }

    private static object Another(Type type, object? now, Permanent host, TestGame game)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(bool)) return now is not true;
        if (type == typeof(int)) return 1;
        if (type == typeof(byte)) return (byte)1;
        if (type == typeof(Guid)) return new Guid(1, 0, 0, new byte[8]);
        if (type == typeof(TrackedObject)) return TrackedObject.Of(host)!;
        if (type == typeof(Majik.Core.Players.Player)) return game.Bob;
        // PermanentState._controlHistory: who controlled it before.
        if (type == typeof(object)) return new[] { game.Bob };
        if (type == typeof(Majik.Core.Players.Player[])) return new[] { game.Bob };
        if (type == typeof(List<TrackedObject>)) return new List<TrackedObject> { TrackedObject.Of(host)! };
        if (type == typeof(CounterCollection))
        {
            var counters = new CounterCollection();
            counters.Add(CounterType.Charge);
            return counters;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            var list = (System.Collections.IList)Activator.CreateInstance(type)!;
            list.Add(null);
            return list;
        }
        return type.IsValueType ? Activator.CreateInstance(type)! : RuntimeHelpers.GetUninitializedObject(type);
    }
}
