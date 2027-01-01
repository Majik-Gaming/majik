using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>CR 601.2g, 605.3a, 613.1f. A grant under a condition that paying can change counts for the payment search
/// only when something in the payment can ask for what it grants.</summary>
public sealed class ManaPaymentGrantedAbilityTests(ITestOutputHelper output)
{
    // CR 702.16b-f: protection says nothing about an ability that another permanent gives its bearer, so the Angel's
    // own payment is that of a 4/4 without it. Serra Angel stands for it.
    [Theory]
    [InlineData(true, false, "{B}{B}{B}{R}", false, 0)]
    [InlineData(true, true, "{B}{B}{B}{R}", false, 0)]
    [InlineData(false, false, "{B}{B}{B}{R}", false, 0)]
    [InlineData(true, false, "{U}{B}{R}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}", true, 10)]
    [InlineData(true, true, "{U}{B}{R}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}", true, 10)]
    [InlineData(false, false, "{U}{B}{R}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}", true, 10)]
    public void PristineAngelCostsTheSearchNothing(bool own, bool tapped, string symbols, bool payable, int most)
    {
        var without = Search("Serra Angel");
        var with = Search("Pristine Angel");
        output.WriteLine($"{symbols}, own {own}, tapped {tapped}: {without.States} states without, {with.States} with");
        Assert.Equal(without.States, with.States);
        Assert.InRange(with.States, 0, most);
        Assert.Equal(payable, with.Plan is not null);
        Assert.Equal(without.Plan, with.Plan);

        (long States, string? Plan) Search(string angel)
        {
            using var game = new TestGame(seed: 7497, orderedManaSearchStateLimit: 1_500);
            var examined = Ready(game, own ? game.Alice : game.Bob, angel);
            if (tapped) examined.Tap();
            foreach (var companion in new[] { "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns" })
                Ready(game, game.Alice, companion);
            game.Place(game.Bob, "Island");
            for (var i = 0; i < 10; i++)
                game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();

            var cost = ManaCost.Parse(symbols);
            var before = ManaPaymentResolver.OrderedSearchStatesTotal;
            var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, Options(game, cost), cost, null,
                everySource: false, out var stop);
            var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
            Assert.Null(stop.Reason);
            if (plan is not null) Assert.True(Payment.PoolAfter(game.Alice, plan)?.CanPay(cost));
            return (states, plan is null ? null
                : string.Join(", ", plan.Select(step => ((ICard)step.Source).Name.Replace(angel, "the Angel"))));
        }
    }

    private static readonly ObjectFilter CreaturesWhileUntapped = ObjectFilter.Is(CardType.Creature)
        & ObjectFilter.YouControl & new ObjectFilter.SourceMatches(new ObjectFilter.Not(new ObjectFilter.IsTappedNow()));

    // Shapes no printed card has yet, beside the two printed ones: the condition turns off when the granter taps.
    private static readonly Dictionary<string, CardDefinition> Made = new[]
    {
        Granter("Protection Warden", new ProtectionGrantDef("red")),
        Granter("Hexproof Warden", new AbilityDef.Keyword("Hexproof")),
        Granter("Ward Warden", new AbilityDef.Keyword("Ward") { Value = 1 }),
        (CardDefinition)CardDefinition.Creature("Mana Warden", "{1}{G}", 1, 1)
            .WithAbility(new StaticTapManaGrant(CreaturesWhileUntapped, new TapManaDef(Seq.Of("{U}")))),
        // "Creatures you control with hexproof have {T}: Add {R}": the mana ability asks for the granted keyword.
        CardDefinition.Creature("Hexproof Singer", "{1}{G}", 1, 1)
            .WithAbility(new StaticTapManaGrant(
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.HasKeyword("Hexproof"),
                new TapManaDef(Seq.Of("{R}")))),
    }.ToDictionary(card => card.Name);

    private static CardDefinition Granter(string name, AbilityDef granted) =>
        CardDefinition.Creature(name, "{1}{G}", 1, 1).WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
            Selector.Permanents(CreaturesWhileUntapped), new LayerPart.Abilities(AbilityChange.Add(granted)))));

    private static readonly string[] Pool =
    [
        "Pristine Angel", "Paradise Druid", "Protection Warden", "Hexproof Warden", "Ward Warden", "Mana Warden",
        "Hexproof Singer", "Citanul Hierophants", "Graven Cairns", "Rakdos Signet", "Fellwar Stone",
    ];

    private static readonly string[] Theirs = ["Pristine Angel", "Protection Warden", "Hexproof Warden", "Mana Warden"];

    private static readonly string[] Costs =
    [
        "{G}{G}", "{U}{U}", "{R}{R}", "{U}{R}", "{G}{G}{G}{G}", "{U}{U}{G}", "{R}{G}{G}", "{4}", "{B}{R}", "{2}{U}{U}",
        "{R}{R}{U}", "{U}{B}{R}{G}",
    ];

    // The search against every order of mana abilities, each activated for real on a fresh board: that reading
    // projects nothing and proves nothing about what stays fixed.
    [Fact]
    public async Task BesideConditionalGrantsTheSearchPaysWhatSomeOrderPays()
    {
        var random = new System.Random(365130);
        var faults = new List<string>();
        var (paid, refused, angelTapped) = (0, 0, 0);
        for (var board = 0; board < 300; board++)
        {
            var mine = Pool.Where(_ => random.Next(3) == 0).Take(5).ToArray();
            var theirs = Theirs.Where(_ => random.Next(4) == 0).ToArray();
            var creatures = random.Next(1, 3);
            var tapped = mine.Where(_ => random.Next(6) == 0).ToHashSet();
            var cost = ManaCost.Parse(Costs[random.Next(Costs.Length)]);

            TestGame Board()
            {
                var game = new TestGame();
                foreach (var name in mine)
                {
                    var permanent = Ready(game, game.Alice, name);
                    if (tapped.Contains(name)) permanent.Tap();
                }
                foreach (var name in theirs) Ready(game, game.Bob, name);
                game.Place(game.Bob, "Island");
                for (var i = 0; i < creatures; i++)
                    game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();
                return game;
            }

            var description = $"board {board}: {cost}; yours {string.Join(", ", mine)}; theirs {string.Join(", ", theirs)}; "
                + $"tapped {string.Join(", ", tapped)}; {creatures} creatures";
            var expected = await SomeOrderPays(Board, cost);

            using var searched = Board();
            var plan = ManaPaymentResolver.FindPayment(searched.Alice.ManaPool, Options(searched, cost), cost, null,
                everySource: false, out var stop);
            var named = plan is null ? "refused" : string.Join(", ", plan.Select(step => ((ICard)step.Source).Name));
            output.WriteLine($"{description} => {named}");
            if (stop.Reason is not null) faults.Add($"{description}: {stop.Reason}");
            if (expected != plan is not null) faults.Add($"{description}: some order pays {expected}, the search says {named}");
            if (plan is null)
            {
                refused++;
                continue;
            }

            paid++;
            if (plan.Any(step => ((ICard)step.Source).Name == "Pristine Angel")) angelTapped++;
            var resolver = new ManaPaymentResolver(searched.Services.Effects);
            foreach (var step in plan)
                if (await resolver.TryProduceAsync(step, searched.Alice, null, default, () => { }) is null)
                    faults.Add($"{description}: {((ICard)step.Source).Name} of {named} produces nothing");
            if (!searched.Alice.ManaPool.CanPay(cost)) faults.Add($"{description}: {named} does not pay");
        }

        output.WriteLine($"{paid} paid, {refused} refused, {angelTapped} tapping the Angel");
        Assert.Empty(faults);
        Assert.InRange(paid, 50, 250);
        Assert.InRange(refused, 50, 250);
        Assert.InRange(angelTapped, 5, 300);
    }

    // CR 603.2e, 603.3b. Auto-pay reads this trigger's damage, even though it resolves after payment.
    [Fact]
    public void TappingTheGranterCanRemoveTheDamageOfALaterTap()
    {
        using var game = new TestGame();
        var damage = new TriggeredAbilityDef(new TriggerDef.BecomesTapped("this creature"),
            new EffectDef.DealDamage(DamagedPlayers.You, new QuantityDef.Fixed(1)));
        var grant = Granter("Damage Warden", damage);
        var warden = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(grant, game.Alice));
        Ready(game, game.Alice, "Llanowar Elves");
        var cost = ManaCost.Parse("{G}");
        Assert.Equal(1, ManaAbilityCosts.TapDamage(Options(game, cost).Single().Single()));
        Assert.False(PaymentCharacteristicStability.IsFixed(game.Alice, CharacteristicSet.None,
            PaymentReadInputs.Tapped, exactAbilities: true));
        warden.Tap();
        Assert.Equal(0, ManaAbilityCosts.TapDamage(Options(game, cost).Single().Single()));
    }

    [Fact]
    public void OnlyTheKeywordCanChangeAKeywordFilter()
    {
        using var game = new TestGame();
        Ready(game, game.Alice, "Protection Warden");
        var reads = ObjectFilter.HasKeyword("Hexproof").Reads;
        Assert.True(PaymentCharacteristicStability.IsFixed(game.Alice, reads, PaymentReadInputs.Tapped));
        Ready(game, game.Alice, "Hexproof Warden");
        Assert.False(PaymentCharacteristicStability.IsFixed(game.Alice, reads, PaymentReadInputs.Tapped));
    }

    // CR 702.10c. An uncertain grant can hide permission to tap even alongside an invisible grant.
    [Fact]
    public void ProtectionAloneLeavesHasteKnown()
    {
        var protection = new ProtectionGrantDef("red");
        Assert.Equal(ManaCharacteristics.AbilityUncertainty.None, Uncertainty(protection));
        Assert.Equal(ManaCharacteristics.AbilityUncertainty.Haste, Uncertainty(protection, new AbilityDef.Keyword("Haste")));
        Assert.Equal(ManaCharacteristics.AbilityUncertainty.Haste | ManaCharacteristics.AbilityUncertainty.NonKeyword,
            Uncertainty(new TapManaDef(Seq.Of("{U}"))));

        static ManaCharacteristics.AbilityUncertainty Uncertainty(params AbilityDef[] grants) =>
            new ManaCharacteristics.Effect(null, default, null, null, Sublayer.Abilities, CharacteristicSet.Abilities,
                CharacteristicSet.None, Opaque: true, AbilityEdit: AbilityChange.Add(grants)).UncertainAbilities;
    }

    // CR 605.3b, 611.3a. Paying red first removes the grant, either by sacrificing its source
    // or by leaving too few creatures for its condition. The other creature must tap for blue first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGrantMustBeUsedBeforeASacrificeEndsIt(bool sacrificeGranter)
    {
        using var game = new TestGame();
        var creatures = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
        if (!sacrificeGranter) creatures &= ObjectFilter.YouControlAtLeast(2, ObjectFilter.Is(CardType.Creature));
        var granter = CardDefinition.Creature("Mana Giver", "{1}", 1, 1)
            .WithAbility(new StaticTapManaGrant(creatures, new TapManaDef(Seq.Of("{U}"))));
        var other = CardDefinition.Creature("Other", "{1}", 1, 1);
        var sacrifice = sacrificeGranter ? granter : other;
        sacrifice.WithAbility(new TapManaDef(Seq.Of("{R}"), SacrificeSelf: true));
        var red = Place(sacrifice);
        var blue = Place(sacrificeGranter ? other : granter);

        var cost = ManaCost.Parse("{U}{R}");
        var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, Options(game, cost), cost, null,
            everySource: false, out var stop);
        Assert.Null(stop.Reason);
        Assert.NotNull(plan);
        Assert.Same(blue, plan[0].Source);
        Assert.Same(red, plan[1].Source);
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        foreach (var step in plan)
            Assert.NotNull(await resolver.TryProduceAsync(step, game.Alice, null, default, () => { }));
        Assert.True(game.Alice.ManaPool.CanPay(cost));

        Permanent Place(CardDefinition definition)
        {
            var creature = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
            creature.ClearSummoningSickness();
            return creature;
        }
    }

    // CR 611.3a. Both creatures have both taps at first. Tapping the blue granter first leaves only red.
    // The remaining ability is at index zero in either order, but it makes a different color.
    [Fact]
    public async Task TheOtherCreatureMustUseTheGrantBeforeItsSourceTaps()
    {
        var red = CardDefinition.Creature("Red Warden", "{1}", 1, 1)
            .WithAbility(new StaticTapManaGrant(CreaturesWhileUntapped, new TapManaDef(Seq.Of("{R}"))));
        TestGame Board()
        {
            var game = new TestGame();
            Ready(game, game.Alice, "Mana Warden");
            ((Permanent)game.Place(game.Alice, DefinitionBuild.Build(red, game.Alice))).ClearSummoningSickness();
            return game;
        }

        var cost = ManaCost.Parse("{U}{U}");
        Assert.True(await SomeOrderPays(Board, cost));
        using var game = Board();
        var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, Options(game, cost), cost, null,
            everySource: false, out var stop);
        Assert.Null(stop.Reason);
        Assert.NotNull(plan);
        Assert.Equal(new[] { "Red Warden", "Mana Warden" }, plan.Select(step => ((ICard)step.Source).Name));
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        foreach (var step in plan)
            Assert.NotNull(await resolver.TryProduceAsync(step, game.Alice, null, default, () => { }));
        Assert.True(game.Alice.ManaPool.CanPay(cost));
    }

    private static async Task<bool> SomeOrderPays(Func<TestGame> board, ManaCost cost)
    {
        var seen = new HashSet<(string Tapped, string Mana)>();
        return await Pays([]);

        async Task<bool> Pays(List<(string Source, int Ability)> done)
        {
            using var game = board();
            var resolver = new ManaPaymentResolver(game.Services.Effects);
            foreach (var step in done)
            {
                var ability = Options(game, cost).Single(group => ((ICard)group[0].Source).Name == step.Source)[step.Ability];
                if (await resolver.TryProduceAsync(ability, game.Alice, null, default, () => { }) is null) return false;
            }
            if (game.Alice.ManaPool.CanPay(cost)) return true;

            // These boards only tap for unrestricted mana. When a grant ends the indices can shift,
            // so compare the actual mana left after replaying the taps.
            var tapped = string.Join(';', done.Select(step => step.Source).Order());
            var mana = string.Join(';', game.Alice.ManaPool.Units.Select(unit => unit.Color).Order());
            if (!seen.Add((tapped, mana))) return false;

            var next = Options(game, cost)
                .SelectMany(group => group.Select((_, index) => (((ICard)group[0].Source).Name, index))).ToList();
            foreach (var step in next)
                if (!done.Any(made => made.Source == step.Item1) && await Pays([.. done, step]))
                    return true;
            return false;
        }
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = Made.TryGetValue(name, out var made)
            ? (Permanent)game.Place(player, DefinitionBuild.Build(made, player))
            : (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static IReadOnlyList<IManaAbility>[] Options(TestGame game, ManaCost cost)
    {
        var search = PaymentContext.For(game.Alice).Search;
        return Payment.ManaSources(game.Alice).Select(card => search.ManualAbilities(game.Alice, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
    }
}
