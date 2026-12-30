using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ConditionalLandManaFamily.FamilyName)]
public sealed class ConditionalLandManaInAGameTests(ITestOutputHelper output)
{
    private const string Mine = "Urza's Mine";
    private const string Plant = "Urza's Power Plant";
    private const string Tower = "Urza's Tower";
    private const string Wastewood = "Wastewood Verge";

    private sealed record Verge(string Plain, string Gated, CardSubtype First, CardSubtype Second);
    private static readonly IReadOnlyDictionary<string, Verge> Verges = new Dictionary<string, Verge>
    {
        ["Blazemire Verge"] = new("B", "R", CardSubtype.Swamp, CardSubtype.Mountain),
        ["Bleachbone Verge"] = new("B", "W", CardSubtype.Plains, CardSubtype.Swamp),
        ["Floodfarm Verge"] = new("W", "U", CardSubtype.Plains, CardSubtype.Island),
        ["Gloomlake Verge"] = new("U", "B", CardSubtype.Island, CardSubtype.Swamp),
        ["Hushwood Verge"] = new("G", "W", CardSubtype.Forest, CardSubtype.Plains),
        ["Riverpyre Verge"] = new("R", "U", CardSubtype.Island, CardSubtype.Mountain),
        ["Sunbillow Verge"] = new("W", "R", CardSubtype.Mountain, CardSubtype.Plains),
        ["Thornspire Verge"] = new("R", "G", CardSubtype.Mountain, CardSubtype.Forest),
        [Wastewood] = new("G", "B", CardSubtype.Swamp, CardSubtype.Forest),
        ["Willowrush Verge"] = new("U", "G", CardSubtype.Forest, CardSubtype.Island),
    };

    private static readonly IReadOnlyDictionary<string, (CardSubtype First, CardSubtype Second, int Mana)> Urza =
        new Dictionary<string, (CardSubtype, CardSubtype, int)>
        {
            [Mine] = (CardSubtype.PowerPlant, CardSubtype.Tower, 2),
            [Plant] = (CardSubtype.Mine, CardSubtype.Tower, 2),
            [Tower] = (CardSubtype.Mine, CardSubtype.PowerPlant, 3),
        };

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<ConditionalLandManaFamily>().Cards();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => Verges.ContainsKey(card.Name) || Urza.ContainsKey(card.Name);
    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayCard);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedManaAtTwoAndFourSeats(string name) => PlayCard(name);

    private static async Task PlayCard(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(playersGame: true);
            NodePilot.Table.Count();
            var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
            Assert.Equal(ZoneType.Battlefield, land.Zone);
            Assert.False(land.IsTapped);
            Assert.Empty(land.ManaCost);
            Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));

            if (Verges.TryGetValue(name, out var verge))
            {
                var basic = Mana(land, verge.Plain);
                var gated = Mana(land, verge.Gated);
                Assert.Equal(2, land.Abilities.OfType<ManaAbility>().Count());
                Witness(game, game.Bob, verge.First, verge.Second);
                Assert.False(gated.CanActivate());
                Assert.True(await Tap(game, game.Alice, land, basic));
                Assert.True(game.Alice.ManaPool.CanPay(ManaCost.Parse(verge.Plain)));
                Assert.True(land.IsTapped);
                land.Untap();
                foreach (var (subtype, produced) in new[] { (verge.First, 1), (verge.Second, 2) })
                {
                    var witness = subtype == verge.First ? Witness(game, game.Alice, subtype) : Witness(game, game.Alice);
                    if (subtype == verge.Second) game.Services.Effects.Register(TypeEffects.AddSubtype(witness, subtype));
                    var before = game.Alice.ManaPool.Total;
                    Assert.True(await Tap(game, game.Alice, land, gated));
                    Assert.Equal(before + 1, game.Alice.ManaPool.Total);
                    Assert.True(game.Alice.ManaPool.CanPay(ManaCost.Parse(new string(verge.Gated[0], produced))));
                    Assert.False(basic.CanActivate());
                    game.Leave(witness, ZoneType.Exile);
                    land.Untap();
                    Assert.False(gated.CanActivate());
                }
            }
            else
            {
                var (first, second, amount) = Urza[name];
                var ability = Assert.Single(land.Abilities.OfType<ManaAbility>());
                Witness(game, game.Bob, CardSubtype.Urzas, first, second);
                Witness(game, game.Alice, first, second);
                Witness(game, game.Alice, CardSubtype.Urzas);
                Assert.True(await Tap(game, game.Alice, land, ability));
                Assert.Equal(1, game.Alice.ManaPool.Colorless);
                land.Untap();
                var witness = Witness(game, game.Alice, CardSubtype.Urzas, first);
                game.Services.Effects.Register(TypeEffects.AddSubtype(witness, second));
                Assert.True(await Tap(game, game.Alice, land, ability));
                Assert.Equal(1 + amount, game.Alice.ManaPool.Colorless);
                game.Leave(witness, ZoneType.Exile);
                game.Leave(land, ZoneType.Exile);
                Assert.Equal(1 + amount, game.Alice.ManaPool.Colorless);
            }
            Assert.Equal(0, game.Services.Stack.Count);
        }
    }

    [Theory]
    [InlineData(Tower, "WCCC", "C")]
    [InlineData(Wastewood, "WB", "B")]
    public async Task PayingInOrderPreservesTheWitnessUntilItsLastUse(string name, string cost, string output)
    {
        using var game = new TestGame(playersGame: true);
        var land = (Permanent)game.Place(game.Alice, name);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var witness = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        if (name == Tower)
        {
            game.Services.Effects.Register(TypeEffects.AddSubtype(witness, CardSubtype.Urzas));
            game.Services.Effects.Register(TypeEffects.AddSubtype(witness, CardSubtype.Mine));
            game.Services.Effects.Register(TypeEffects.AddSubtype(witness, CardSubtype.PowerPlant));
        }
        witness.Tap();
        var index = land.Abilities.OfType<ManaAbility>().ToList().IndexOf(Mana(land, output));
        var total = TotalCost.OfMana(ManaCost.Parse(cost), ManaSpendContext.None);
        var fork = SandboxGame.From(game.Players, new GameRandom(41), _ => new ScriptedAgent(),
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var payer = fork.Game.Players.Single(player => player.Id == game.Alice.Id);
        using (fork.Driver.Open())
            await Pay(payer, (Permanent)fork.State.CardMap[land.InstanceId], fork.State.CardMap[altar.InstanceId],
                fork.State.CardMap[witness.InstanceId], fork.Driver.ContextFor(payer), sacrificeFirst: false);

        Assert.False(land.IsTapped);
        Assert.Equal(ZoneType.Battlefield, witness.Zone);
        await Pay(game.Alice, land, altar, witness, game.Context(), sacrificeFirst: true);

        async Task Pay(Player who, Permanent source, ICard sacrificeSource, ICard toSacrifice, GameContext position, bool sacrificeFirst)
        {
            var make = ManaAbilityUse.Of(source, index);
            var sacrifice = ManaAbilityUse.Of(sacrificeSource, 0) with { CostObjects = [toSacrifice] };
            var context = PaymentContext.For(who);
            var plan = Payment.PlanWith(total, context, sacrificeFirst ? [sacrifice, make] : [make, sacrifice]);
            Assert.Equal(!sacrificeFirst, Payment.Validate(total, plan, context).IsValid);
            Assert.Equal(!sacrificeFirst, (await Payment.ExecuteAsync(total, plan, context, position)).Paid);
            Assert.Equal(!sacrificeFirst, source.IsTapped);
            Assert.Equal(sacrificeFirst ? ZoneType.Battlefield : ZoneType.Graveyard, toSacrifice.Zone);
        }
    }

    [Fact]
    public async Task TowerCountsTheMissingLandTypeItGainsAsItTaps()
    {
        using var game = new TestGame(playersGame: true);
        var tower = (Permanent)game.Place(game.Alice, Tower);
        game.Place(game.Alice, Plant);
        var asTapped = ContinuousEffectDef.Of(Selector.SourceMatching(ObjectFilter.Tapped),
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Mine])));
        game.Services.Effects.Register(new DefinedStaticEffect(asTapped, Layer.Type, tower));

        Assert.False(CurrentCharacteristics.HasSubtype(tower, CardSubtype.Mine));
        var cost = TotalCost.OfMana(ManaCost.Parse("CCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var plan = Payment.PlanWith(cost, context, [ManaAbilityUse.Of(tower, 0)]);
        Assert.True(Payment.Validate(cost, plan, context).IsValid);
        var ability = Mana(tower, "C");
        Assert.True(await Tap(game, game.Alice, tower, ability));
        Assert.True(CurrentCharacteristics.HasSubtype(tower, CardSubtype.Mine));
        Assert.Equal(3, game.Alice.ManaPool.Colorless);
    }

    [Fact]
    public void WitnessesUseTheCurrentControllerAndEffectiveTypes()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        using var scope = game.Game.EnterScope();
        var tower = (Permanent)game.Place(game.Alice, Tower);
        var witness = Witness(game, game.Bob, CardSubtype.Urzas, CardSubtype.Mine, CardSubtype.PowerPlant);
        var ability = Mana(tower, "C");
        Assert.Equal(1, ability.ManaGenerated.Colorless);

        witness.ChangeController(game.Alice);
        Assert.Equal(3, ability.ManaGenerated.Colorless);
        PhaseGroups.Apply([witness], []);
        Assert.Equal(1, ability.ManaGenerated.Colorless);
        PhaseGroups.Apply([], [witness]);
        Assert.Equal(3, ability.ManaGenerated.Colorless);

        var converter = (Permanent)game.Place(game.Carol, "Sol Ring");
        var island = TypeEffects.SetLandTypes(converter, Selector.Permanents(ObjectFilter.Is(CardSubtype.Mine)), [CardSubtype.Island]);
        game.Services.Effects.Register(island);
        Assert.Equal(1, ability.ManaGenerated.Colorless);
        game.Leave(converter, ZoneType.Exile);
        Assert.Equal(3, ability.ManaGenerated.Colorless);

        var newController = game.Players[3];
        tower.ChangeController(newController);
        Assert.Equal(1, Mana(tower, "C").ManaGenerated.Colorless);
        witness.ChangeController(newController);
        Assert.Equal(3, Mana(tower, "C").ManaGenerated.Colorless);
    }

    [Theory]
    [InlineData(8, 0)]
    [InlineData(12, 3)]
    [InlineData(20, 5)]
    public void AShortPaymentStaysCompactWithAStolenCreature(int lands, int treasures)
    {
        using var game = new TestGame(playersGame: true);
        game.Place(game.Alice, Tower);
        Witness(game, game.Alice, CardSubtype.Urzas, CardSubtype.Mine, CardSubtype.PowerPlant).Tap();
        game.Place(game.Alice, Wastewood);
        for (var i = 0; i < lands - 3; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < treasures; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var stolen = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        var possible = TotalCost.OfMana(ManaCost.Parse($"{{{lands - 3 + treasures}}}BCCC"), ManaSpendContext.None);
        var impossible = TotalCost.OfMana(ManaCost.Parse($"{{{lands - 2 + treasures}}}BCCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        Assert.True(Payment.IsPayable(possible, context));
        ManaPaymentResolver.ResetSearchStates();
        Assert.False(Payment.IsPayable(impossible, context));
        var states = ManaPaymentResolver.SearchStatesTotal;
        var allocated = AllocationMeasurement.MeasureBytes(() => Payment.IsPayable(impossible, context));
        Assert.Equal(0, states);
        var bytes = allocated.AtMost(4_000_000);
        output.WriteLine($"{lands} lands and {treasures} Treasures: {states} payment states, {bytes:N0} allocated bytes.");
    }

    /// <summary>CR 601.2g, 608.2h. With no type effect in play the payment reads the live board, and it still leaves
    /// out a witness that an earlier activation sacrificed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWitnessThatSacrificesItselfForManaIsCountedOnlyBeforeThat(bool sacrificeFirst)
    {
        using var game = new TestGame(playersGame: true);
        var towers = new[] { game.Place(game.Alice, Tower), game.Place(game.Alice, Tower) };
        var witness = game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Land("Witness")
            .WithSubtypes(CardSubtype.Urzas, CardSubtype.Mine, CardSubtype.PowerPlant)
            .WithAbility(new TapManaDef(Seq.Of("{W}"), SacrificeSelf: true)).Build(), game.Alice));
        var total = TotalCost.OfMana(ManaCost.Parse("WCCCCCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        Assert.True(Payment.IsPayable(total, context));
        ManaPaymentResolver.ResetSearchStates();
        Assert.False(Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse("WCCCCCCC"), ManaSpendContext.None), context));
        Assert.Equal(0, ManaPaymentResolver.SearchStatesTotal); // Losing the witness only lowers what the Towers show.

        ICard[] order = sacrificeFirst ? [towers[0], witness, towers[1]] : [.. towers, witness];
        var plan = Payment.PlanWith(total, context, [.. order.Select(source => ManaAbilityUse.Of(source, 0))]);
        Assert.Equal(!sacrificeFirst, Payment.Validate(total, plan, context).IsValid);
        Assert.Equal(!sacrificeFirst, (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid);
    }

    /// <summary>CR 305.7, 605.3b, 608.2h. The payer sacrifices the permanent that keeps the Mine from being a Mine: the
    /// Tower makes more than it shows as the payment begins.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePaymentFindsTheLargerOutputAfterTheEffectThatPreventedItHasEnded(bool altar)
    {
        using var game = new TestGame(playersGame: true);
        var tower = (Permanent)game.Place(game.Alice, Tower);
        ((Permanent)game.Place(game.Alice, Mine)).Tap();
        ((Permanent)game.Place(game.Alice, Plant)).Tap();
        var converter = altar ? (Permanent)game.Place(game.Alice, "Grizzly Bears")
            : (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Land("Converter")
                .WithAbility(new TapManaDef(Seq.Of("{W}"), SacrificeSelf: true)).Build(), game.Alice));
        game.Services.Effects.Register(TypeEffects.SetLandTypes(converter,
            Selector.Permanents(ObjectFilter.Is(CardSubtype.Mine)), [CardSubtype.Island]));
        Assert.Equal(1, Mana(tower, "C").ManaGenerated.Colorless);
        var sacrifice = altar ? ManaAbilityUse.Of(game.Place(game.Alice, "Phyrexian Altar"), 0) with { CostObjects = [converter] }
            : ManaAbilityUse.Of(converter, 0);

        var total = TotalCost.OfMana(ManaCost.Parse("WCCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        Assert.True(Payment.IsPayable(total, context));
        var plan = Payment.PlanWith(total, context, [sacrifice, ManaAbilityUse.Of(tower, 0)]);
        Assert.True(Payment.Validate(total, plan, context).IsValid);
        Assert.True((await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    /// <summary>CR 608.2h. An alternate bundle of another color is no upper bound for the base output: losing the
    /// witness gives mana the opening does not show, and an unreadable land type or controller guarantees neither color.</summary>
    [Fact]
    public async Task AnAlternateOfAnotherColorNeitherBoundsNorGuaranteesTheBaseOutput()
    {
        var both = new ConditionDef.YouControlBoth(ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSubtype.Mine),
            ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSubtype.PowerPlant));
        var river = CardDefinition.Land("River").WithAbility(new TapManaDef(Seq.Of("{U}"), Alternate: new(both, "{B}"))).Build();

        using (var game = new TestGame(playersGame: true))
        {
            var land = game.Place(game.Alice, DefinitionBuild.Build(river, game.Alice));
            game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Land("Witness")
                .WithSubtypes(CardSubtype.Urzas, CardSubtype.Mine, CardSubtype.PowerPlant)
                .WithAbility(new TapManaDef(Seq.Of("{W}"), SacrificeSelf: true)).Build(), game.Alice));
            Assert.Equal(ManaCost.Parse("B"), Assert.Single(land.Abilities.OfType<ManaAbility>()).ManaGenerated);
            var context = PaymentContext.For(game.Alice);
            Assert.True(Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse("WB"), ManaSpendContext.None), context));
            Assert.True(Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse("WU"), ManaSpendContext.None), context));
            Assert.False(Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse("UB"), ManaSpendContext.None), context));
        }

        foreach (var unreadableController in new[] { false, true })
        {
            using var game = new TestGame(playersGame: true);
            var land = game.Place(game.Alice, DefinitionBuild.Build(river, game.Alice));
            var mountain = game.Place(game.Alice, "Mountain");
            var witness = (Permanent)game.Place(game.Alice, "Wastes");
            witness.Tap();
            // The library term is true here, but a payment cannot read it (as in LandCountManaInAGameTests).
            var unreadable = unreadableController ? ObjectFilter.Any : ObjectFilter.OnTheBattlefield(ObjectFilter.Named("Wastes"))
                & (new ObjectFilter.ALibraryIsAtMost(9999) | ObjectFilter.Any);
            if (unreadableController) game.Services.Effects.Register(new UnprojectedControl());
            game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.SourceMatching(unreadable),
                new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Mine, CardSubtype.PowerPlant]))), Layer.Type, witness));
            Assert.True(CurrentCharacteristics.HasSubtype(witness, CardSubtype.Mine));
            var total = TotalCost.OfMana(ManaCost.Parse("RU"), ManaSpendContext.None);
            var context = PaymentContext.For(game.Alice);
            var plan = Payment.PlanWith(total, context, [ManaAbilityUse.Of(mountain, 0), ManaAbilityUse.Of(land, 0)]);
            Assert.False(Payment.Validate(total, plan, context).IsValid);
            Assert.False((await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid);
        }
    }

    /// <summary>CR 305.6, 305.7, 602.5b. A Verge that gains one of its two land types counts itself, and one that is set
    /// to another basic land type has neither of its own abilities until that ends.</summary>
    [Fact]
    public void AVergeCountsItselfAndLosesBothAbilitiesToANewLandType()
    {
        foreach (var (name, verge) in Verges)
        {
            using var game = new TestGame(playersGame: true);
            var land = (Permanent)game.Place(game.Alice, name);
            var own = land.Abilities.OfType<ManaAbility>().ToArray();
            Assert.False(own[1].CanActivate());
            foreach (var subtype in new[] { verge.First, verge.Second })
            {
                using var other = new TestGame(playersGame: true);
                var self = (Permanent)other.Place(other.Alice, name);
                other.Services.Effects.Register(TypeEffects.AddSubtype(self, subtype));
                Assert.True(Mana(self, verge.Gated).CanActivate());
            }

            game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Land("Witness").WithSubtypes(verge.First).Build(), game.Alice));
            var harbinger = game.Place(game.Bob, "Harbinger of the Seas");
            var intrinsic = Assert.Single(EffectiveManaAbilities.For(land, game.Services.Effects, game.Alice));
            Assert.Equal(ManaCost.Parse("U"), intrinsic.ManaGenerated);
            Assert.DoesNotContain(intrinsic, own);
            game.Leave(harbinger, ZoneType.Exile);
            Assert.True(own[0].CanActivate());
            Assert.Equal(2, EffectiveManaAbilities.For(land, game.Services.Effects, game.Alice).Count());
        }
    }

    [Theory]
    [InlineData("{T}: Add {C}. If you control an Urza's Mine and a Tower Worker, add {C}{C} instead.")]
    [InlineData("{T}: Add {B}. Activate only if you control a Swamp or a Forest and only once each turn.")]
    [InlineData("{T}: Add {B}. Activate only if you control a Swamp or an Forest.")]
    public void UnsupportedConditionsAreRefused(string line) =>
        Assert.Null(new ConditionalLandManaFamily().ParametersOf(null, line));

    // Says that it can change who controls the Wastes, not when.
    private sealed class UnprojectedControl : ContinuousEffect
    {
        internal override ContinuousEffectDef PaymentFootprint { get; } = new(Selector.Permanents(ObjectFilter.Named("Wastes")),
            [new LayerPart.Control(PlayerSelector.You)], DurationDef.Indefinite);
        public override Layer Layer => Layer.Control;
        public override bool AppliesTo(Creature creature) => false;
        public override void Apply(CreatureCharacteristics chars) { }
    }

    private static Permanent Witness(TestGame game, Player who, params CardSubtype[] types) =>
        (Permanent)game.Place(who, DefinitionBuild.Build(CardDefinition.Land("Witness").WithSubtypes(types).Build(), who));

    private static ManaAbility Mana(Permanent source, string color) =>
        Assert.Single(source.Abilities.OfType<ManaAbility>(), option =>
            option.ManaGenerated == ManaCost.Parse(color) || option.PostCostOutput is not null && color == "C");

    private static Task<bool> Tap(TestGame game, Player who, Permanent land, ManaAbility ability) =>
        game.ActAsync(who, new PriorityAction.ActivateManaAbility(land, ability));
}
