using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(LandCountManaFamily.FamilyName)]
public sealed class LandCountManaInAGameTests(ITestOutputHelper output)
{
    internal const string Temple = "Temple of the False God";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Temple;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Temple, 1)]
    public async Task OnlyAFifthControlledLandEnablesThePrintedActivation(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, "Forest");
        var witness = (Permanent)game.Place(game.Alice, "Mind Stone");
        witness.EnterTapped();
        var temple = (Permanent)game.Place(game.Alice, Temple, ZoneType.Hand);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(temple)));
        Assert.Equal(ZoneType.Battlefield, temple.Zone);
        Assert.True(CurrentCharacteristics.HasType(temple, CardType.Land));
        Assert.False(temple.HasSupertype(CardSupertype.Basic));
        Assert.Empty(temple.ManaCost);
        var activation = Mana(temple);
        Assert.Equal(ManaCost.Parse("CC"), activation.ManaGenerated);

        Assert.False(Offered(game, game.Alice, temple));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(temple, activation)));

        Assert.False(temple.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        game.Services.Effects.Register(TypeEffects.AddType(witness, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(witness, CardType.Land));

        Assert.True(Offered(game, game.Alice, temple));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(temple, activation)));

        Assert.True(temple.IsTapped);
        Assert.True(game.Alice.ManaPool.CanPay(ManaCost.Parse("CC")));
        Assert.False(game.Alice.ManaPool.CanPay(ManaCost.Parse("CCC")));
        Assert.False(game.Alice.ManaPool.CanPay(ManaCost.Parse("R")));
        Assert.Equal(0, game.Services.Stack.Count);

        game.Place(game.Alice, "Mountain");
        temple.Untap();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(temple, activation)));
        Assert.Equal(4, game.Alice.ManaPool.Colorless);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OrderedPaymentCountsOnlyLandsRemainingWhenTempleTaps(bool sacrificeFirst, bool becameLand)
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(game.Alice, Temple);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        var fifth = (Permanent)game.Place(game.Alice, becameLand ? "Grizzly Bears" : "Dryad Arbor");
        if (becameLand) game.Services.Effects.Register(TypeEffects.AddType(fifth, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(fifth, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(fifth, CardType.Creature));

        var mana = ManaCost.Parse("WCC");
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var produce = ManaAbilityUse.Of(temple, 0);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [fifth] };
        var explicitPlan = Payment.PlanWith(total, context, sacrificeFirst ? [sacrifice, produce] : [produce, sacrifice]);
        Assert.Contains(Payment.Offers(total, context), offer => offer.Source == temple && offer.Use.Ability == produce.Ability);
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var named = resolver.PlanFor(game.Alice, mana, new SourceChoice([altar, temple]), ManaSpendContext.None,
            spendAsAnyColor: false, out _, out _);
        Assert.NotNull(named);
        Assert.Equal(new ICard[] { temple, altar }, named.Select(use => use.Source));

        Assert.Equal(!sacrificeFirst, Payment.Validate(total, explicitPlan, context).IsValid);
        Assert.Equal(!sacrificeFirst, (await Payment.ExecuteAsync(total, explicitPlan, context, game.Context())).Paid);
        Assert.Equal(!sacrificeFirst, temple.IsTapped);
        Assert.Equal(sacrificeFirst ? ZoneType.Battlefield : ZoneType.Graveyard, fifth.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task ACopiedTempleReadsItsOwnControllerAndRebindsInAFork()
    {
        using var live = new TestGame(carol: new TestSeat(), playersGame: true);
        live.SetTurn(live.Bob, turn: 2);
        var temple = (Permanent)live.Place(live.Alice, Temple);
        var stage = (Permanent)live.Place(live.Bob, "Thespian's Stage");
        for (var i = 0; i < 4; i++) live.Place(live.Alice, "Mountain");
        for (var i = 0; i < 3; i++) live.Place(live.Bob, "Swamp");
        for (var i = 0; i < 3; i++) live.Place(live.Carol, "Forest");
        live.AddMana(live.Bob, "{2}");
        var copy = Assert.Single(stage.Abilities.OfType<ActivatedAbility>(), ability => ability is not IManaAbility);
        Assert.True(await live.ActivateAsync(live.Bob, copy, temple));
        await live.ResolveAsync();
        Assert.Equal(Temple, live.Services.Effects.Compute(stage).Name);
        if (stage.IsTapped) stage.Untap();
        var copied = Mana(stage);
        Assert.Same(stage, copied.Source);
        Assert.Equal(ManaCost.Parse("CC"), copied.ManaGenerated);
        Assert.False(Offered(live, live.Bob, stage));
        Assert.False(await live.ActAsync(live.Bob, new PriorityAction.ActivateManaAbility(stage, copied)));
        Assert.True(Mana(temple).CanActivate());

        live.Services.Effects.Register(ControlEffects.Gain(stage, live.Carol));
        live.SetTurn(live.Carol, turn: 3);
        Assert.False(Offered(live, live.Carol, stage));
        live.Place(live.Carol, "Forest");
        Assert.True(Offered(live, live.Carol, stage));
        Assert.False(Offered(live, live.Bob, stage));

        var fork = SandboxGame.From(live.Players, new GameRandom(348941405), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var forkStage = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[stage.InstanceId]);
        var forkCarol = fork.Game.Players.Single(player => player.Id == live.Carol.Id);
        var forkMana = Mana(forkStage);
        Assert.Same(forkStage, forkMana.Source);
        Assert.True(forkMana.CanActivate());
        using (fork.Driver.Open())
            Assert.True(await fork.Driver.ActAsync(forkCarol, new PriorityAction.ActivateManaAbility(forkStage, forkMana)));
        Assert.True(forkCarol.ManaPool.CanPay(ManaCost.Parse("CC")));
        Assert.True(forkStage.IsTapped);
        Assert.True(live.Carol.ManaPool.IsEmpty);
        Assert.False(stage.IsTapped);
        Assert.True(await live.ActAsync(live.Carol, new PriorityAction.ActivateManaAbility(stage, Mana(stage))));
        Assert.True(live.Carol.ManaPool.CanPay(ManaCost.Parse("CC")));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public async Task TappedLandsStillCountAndThePlanPaysExactlyTwoColorless(int lands)
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(game.Alice, Temple);
        for (var i = 1; i < lands; i++) ((Permanent)game.Place(game.Alice, "Mountain")).Tap();

        Assert.True(Offered(game, game.Alice, temple));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(temple, Mana(temple))));
        Assert.Equal(2, game.Alice.ManaPool.Total);
        Assert.Equal(2, game.Alice.ManaPool.Colorless);
        Assert.Equal(0, game.Services.Stack.Count);
    }

    [Fact]
    public void TheCountReadsCurrentTypesAndTheCurrentControllerOfTheTemple()
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(game.Alice, Temple);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        var theirs = (Permanent)game.Place(game.Bob, "Forest");
        var mana = Mana(temple);
        Assert.False(mana.CanActivate());

        var becomesLand = TypeEffects.AddType(stone, CardType.Land);
        game.Services.Effects.Register(becomesLand);
        Assert.True(mana.CanActivate());
        game.Services.Effects.Unregister(becomesLand);
        Assert.False(mana.CanActivate());

        var stolen = ControlEffects.Gain(theirs, game.Alice);
        game.Services.Effects.Register(stolen);
        Assert.True(mana.CanActivate());
        game.Services.Effects.Unregister(stolen);
        Assert.False(mana.CanActivate());

        for (var i = 0; i < 5; i++) game.Place(game.Bob, "Swamp");
        game.Services.Effects.Register(ControlEffects.Gain(temple, game.Bob));
        Assert.True(mana.CanActivate());
        foreach (var swamp in game.Bob.Zones.Battlefield.CardsView.Where(card => card.Name == "Swamp").Take(3).ToArray())
            game.Services.Zones.MoveCard(swamp, ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.False(mana.CanActivate());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnEarlierActivationThatRemovesTheFifthLandsEffectRefusesTheTemple(bool control, bool sacrificeFirst)
    {
        using var game = new TestGame();
        var temple = (Permanent)game.Place(game.Alice, Temple);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        Permanent source;
        for (var i = 0; i < (control ? 3 : 2); i++) game.Place(game.Alice, "Mountain");
        if (control)
        {
            source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            var theirs = (Permanent)game.Place(game.Bob, "Forest");
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(theirs, game.Alice, source));
        }
        else
        {
            // CR 613.1d. The fifth land is a Mind Stone while the Bears' static ability lasts.
            source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Place(game.Alice, "Mind Stone");
            game.Place(game.Alice, "Mountain");
            game.Services.Effects.Register(StoneIsALand(source, ObjectFilter.Any));
        }
        Assert.True(Mana(temple).CanActivate());

        var total = TotalCost.OfMana(ManaCost.Parse("WCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var produce = ManaAbilityUse.Of(temple, 0);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [source] };
        var plan = Payment.PlanWith(total, context, sacrificeFirst ? [sacrifice, produce] : [produce, sacrifice]);

        Assert.Equal(!sacrificeFirst, Payment.Validate(total, plan, context).IsValid);
        Assert.Equal(!sacrificeFirst, (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid);
        Assert.Equal(!sacrificeFirst, temple.IsTapped);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnUnknownLandTypeNeverOffersManaTheLiveActivationRefuses(bool sacrificeGiant, bool sacrificeFirst)
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(game.Alice, Temple);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mind Stone");
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        // The fifth land exists only while the Giant does. The library term is true here, but
        // a payment preview cannot read it, so the type is unknown after an earlier activation.
        game.Services.Effects.Register(StoneIsALand(dragon,
            ObjectFilter.OnTheBattlefield(ObjectFilter.Named("Hill Giant"))
            & (new ObjectFilter.ALibraryIsAtMost(9999) | ObjectFilter.Any)));
        Assert.True(Mana(temple).CanActivate());
        var victim = sacrificeGiant ? giant : (Permanent)game.Place(game.Alice, "Grizzly Bears");

        var total = TotalCost.OfMana(ManaCost.Parse("WCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var produce = ManaAbilityUse.Of(temple, 0);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [victim] };
        var plan = Payment.PlanWith(total, context, sacrificeFirst ? [sacrifice, produce] : [produce, sacrifice]);
        var valid = Payment.Validate(total, plan, context).IsValid;
        output.WriteLine($"giant {sacrificeGiant}, sacrifice first {sacrificeFirst}: valid {valid}");

        if (sacrificeGiant && sacrificeFirst) Assert.False(valid);
        if (!sacrificeFirst) Assert.True(valid);
        Assert.Equal(valid, (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid);
        Assert.Equal(valid, temple.IsTapped);
    }

    /// <summary>CR 611.2b, 613.1b. "For as long as you control" a permanent leaves the projected controller
    /// unknown, so the count is settled by proving that the earlier activation cannot change it.</summary>
    [Theory]
    [InlineData("tap", false, true)]
    [InlineData("tap", true, true)]
    [InlineData("bears", false, true)]
    [InlineData("bears", true, true)]
    [InlineData("land", false, false)]
    [InlineData("land", true, false)]
    [InlineData("keeper", false, false)]
    [InlineData("keeper", true, false)]
    public async Task AnUnknownControllerIsSettledByWhatTheEarlierActivationCanChange(string first, bool templeIsStolen, bool pays)
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(templeIsStolen ? game.Bob : game.Alice, Temple);
        var keeper = (Permanent)game.Place(game.Alice, "Sower of Temptation");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var arbor = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var stolen = templeIsStolen ? temple : (Permanent)game.Place(game.Bob, "Forest");
        if (templeIsStolen) game.Place(game.Alice, "Forest");
        game.Services.Effects.Register(ControlEffects.GainWhile(stolen, game.Alice, keeper,
            new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.ControlledByYou)))));
        Assert.Same(game.Alice, stolen.Controller);
        Assert.Equal(5, game.Alice.Zones.Battlefield.CardsView.Count(card => CurrentCharacteristics.HasType(card, CardType.Land)));

        var total = TotalCost.OfMana(ManaCost.Parse("RCC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var earlier = first switch
        {
            "tap" => ManaAbilityUse.Of(mountain, 0),
            "bears" => Sacrifice(bears),
            "land" => Sacrifice(arbor),
            _ => Sacrifice(keeper),
        };
        var plan = Payment.PlanWith(total, context, [earlier, ManaAbilityUse.Of(temple, 0)]);

        Assert.True(Payment.IsPayable(total, context));
        Assert.Equal(pays, Payment.Validate(total, plan, context).IsValid);
        Assert.Equal(pays, (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid);
        Assert.Equal(pays, temple.IsTapped);

        ManaAbilityUse Sacrifice(Permanent victim) => ManaAbilityUse.Of(altar, 3) with { CostObjects = [victim] };
    }

    /// <summary>CR 305.7, 613.1d. Set to a basic land type, Temple loses its ability, with five lands in play.</summary>
    [Fact]
    public async Task ATempleThatBecomesAMountainTapsForRedOnly()
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(game.Alice, Temple);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest");
        var printed = Mana(temple);
        game.Enter(game.Alice, "Blood Moon");

        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(temple, printed)));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        var intrinsic = Assert.Single(EffectiveManaAbilities.For(temple, game.Services.Effects, game.Alice));
        Assert.Equal(ManaCost.Parse("R"), intrinsic.ManaGenerated);
    }

    /// <summary>CR 109.5, 602.5b. A permanent that gains the ability counts its own controller's lands.</summary>
    [Fact]
    public void AGrantedActivationCountsTheLandsOfItsBearersController()
    {
        using var game = new TestGame(playersGame: true);
        var temple = game.Place(game.Bob, Temple);
        for (var i = 0; i < 5; i++) game.Place(game.Bob, "Forest");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");

        var granted = Assert.IsType<ManaAbility>(Assert.Single(GrantedActivatedAbilities.For(
            [temple], stone, game.Alice, stone, EmbeddedCardRepository.Shared.GetByName)));
        Assert.Equal(ManaCost.Parse("CC"), granted.ManaGenerated);
        Assert.False(granted.CanActivate());
        game.Place(game.Alice, "Mountain");
        Assert.True(granted.CanActivate());
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(4, false)]
    public async Task TwoTemplesEachCountThemselvesAndEachOther(int lands, bool makes)
    {
        using var game = new TestGame(playersGame: true);
        var first = (Permanent)game.Place(game.Alice, Temple);
        var second = (Permanent)game.Place(game.Alice, Temple);
        for (var i = 2; i < lands; i++) game.Place(game.Alice, "Mountain");

        Assert.Equal(makes, await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(first, Mana(first))));
        Assert.Equal(makes, await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(second, Mana(second))));
        Assert.Equal(makes ? 4 : 0, game.Alice.ManaPool.Total);
    }

    [Fact]
    public void APlanNamingATempleThatLeftAndReturnedIsRefused()
    {
        using var game = new TestGame(playersGame: true);
        var temple = (Permanent)game.Place(game.Alice, Temple);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var total = TotalCost.OfMana(ManaCost.Parse("CC"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var plan = Payment.PlanWith(total, context, [ManaAbilityUse.Of(temple, 0)]);
        Assert.True(Payment.Validate(total, plan, context).IsValid);

        game.Services.Zones.MoveCard(temple, ZoneType.Battlefield, ZoneType.Hand);
        game.Services.Zones.MoveCard(temple, ZoneType.Hand, ZoneType.Battlefield);

        Assert.False(Payment.Validate(total, plan, context).IsValid);
    }

    [Fact]
    public async Task AForkReadsItsOwnLands()
    {
        using var live = new TestGame(playersGame: true);
        var temple = (Permanent)live.Place(live.Alice, Temple);
        for (var i = 0; i < 4; i++) live.Place(live.Alice, "Mountain");
        var fork = SandboxGame.From(live.Players, new GameRandom(348941405), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkTemple = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[temple.InstanceId]);
        var forkAlice = fork.Game.Players.Single(player => player.Id == live.Alice.Id);
        Assert.True(Mana(forkTemple).CanActivate());

        var gone = forkAlice.Zones.Battlefield.CardsView.First(card => card.Name == "Mountain");
        forkAlice.Zones.Battlefield.RemoveCard(gone);

        Assert.False(Mana(forkTemple).CanActivate());
        Assert.True(Mana(temple).CanActivate());
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.ActivateManaAbility(temple, Mana(temple))));
    }

    [Theory]
    [InlineData(8, 0, false)]
    [InlineData(8, 3, false)]
    [InlineData(8, 5, false)]
    [InlineData(12, 0, false)]
    [InlineData(12, 3, false)]
    [InlineData(12, 5, false)]
    [InlineData(20, 0, false)]
    [InlineData(20, 3, false)]
    [InlineData(20, 5, false)]
    [InlineData(8, 0, true)]
    [InlineData(8, 3, true)]
    [InlineData(8, 5, true)]
    [InlineData(12, 0, true)]
    [InlineData(12, 3, true)]
    [InlineData(12, 5, true)]
    [InlineData(20, 0, true)]
    [InlineData(20, 3, true)]
    [InlineData(20, 5, true)]
    public async Task ThePaymentSearchStaysCompact(int lands, int treasures, bool ordinary)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 6);
        Permanent source;
        if (ordinary)
        {
            // The control: the same output with no activation restriction.
            var plain = new Land("Plain double") { Owner = game.Alice, Controller = game.Alice };
            plain.AddAbility(new ManaAbility(plain, game.Alice, ManaCost.Parse("CC")));
            source = (Permanent)game.Place(game.Alice, plain);
        }
        else source = (Permanent)game.Place(game.Alice, Temple);
        for (var i = 1; i < lands; i++) game.Place(game.Alice, "Mountain");
        for (var i = 0; i < treasures; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var maximum = lands + 1 + treasures;
        var context = PaymentContext.For(game.Alice);
        var states = new List<long>();
        foreach (var amount in new[] { maximum, maximum + 1 })
        {
            var cost = TotalCost.OfMana(ManaCost.Parse($"{{{amount - 2}}}{{C}}{{C}}"), ManaSpendContext.None);
            ManaPaymentResolver.ResetSearchStates();
            Assert.Equal(amount == maximum, Payment.IsPayable(cost, context));
            states.Add(ManaPaymentResolver.SearchStatesTotal);
        }

        var spell = game.Place(game.Alice, "Fireball", ZoneType.Hand);
        var remote = new RemoteAgent(game.Alice, id => id == spell.InstanceId ? spell : null);
        ManaPaymentResolver.ResetSearchStates();
        var pending = remote.ChooseXAsync(game.Context(game.Alice), spell);
        var maxX = remote.PendingPayload?.MaxX;
        states.Add(ManaPaymentResolver.SearchStatesTotal);
        remote.Submit(new ChooseXCommand(0) { PlayerId = game.Alice.Id });
        await pending.WaitAsync(HangGuard.Bound);
        Assert.Equal(maximum - 1, maxX);

        var request = TestPayments.Request(game.Alice, $"{{{maximum - 2}}}{{C}}{{C}}");
        ManaPaymentResolver.ResetSearchStates();
        var named = game.Alice.Zones.Battlefield.CardsView.ToArray();
        var plan = Assert.IsType<PaymentPlan>(request.PlanFrom(named));
        Assert.True(Payment.Validate(request.Cost, plan, context).IsValid);
        var namingStates = ManaPaymentResolver.SearchStatesTotal;

        output.WriteLine($"{(ordinary ? "ordinary" : "Temple")} {lands} lands, {treasures} Treasures: "
            + $"payable {states[0]}, short {states[1]}, X {states[2]}, named {namingStates}");
        Assert.All(states, count => Assert.True(count <= 64 * lands, $"{count} states on {lands} lands"));
        Assert.True(namingStates <= 128 * lands, $"{namingStates} states naming on {lands} lands");
    }

    private static DefinedStaticEffect StoneIsALand(Permanent source, ObjectFilter condition) => new(
        ContinuousEffectDef.Of((ViewSelector)Selector.Permanents(ObjectFilter.Named("Mind Stone") & condition),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Land]))), Layer.Type, source);

    private static bool Offered(TestGame game, Player player, Permanent land) => PriorityLegalActions.Build(game.Context(player))
        .ActivatableAbilities.Any(ability => ability.PermanentInstanceId == land.InstanceId && ability.Kind == PriorityLegalActions.ManaKind);

    private static ManaAbility Mana(Permanent land) => Assert.Single(land.EffectiveAbilities.OfType<ManaAbility>());
}
