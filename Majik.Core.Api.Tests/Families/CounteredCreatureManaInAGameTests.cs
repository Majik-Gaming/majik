using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(CounteredCreatureManaFamily.FamilyName)]
public sealed partial class CounteredCreatureManaInAGameTests
{
    private const string Rishkar = "Rishkar, Peema Renegade";
    private static readonly ManaCost Green = ManaCost.Parse("G");

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Rishkar;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryCountersUpToTwoCreaturesAndOnlyItsControllersCreaturesCanUseTheMana(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(alice: seat, bob: seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var payer = game.Players[^1];
        game.SetTurn(payer);
        var yours = (Permanent)game.Place(payer, "Grizzly Bears");
        yours.ClearSummoningSickness();
        var opponents = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Script(payer).QueueTargets([yours, opponents]);
        var rishkar = (Permanent)await ScenarioKit.Cast(game, payer, Rishkar, "2G");
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));

        await game.ResolveAsync();

        Assert.Equal(1, yours.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, opponents.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, rishkar.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(Payment.AbilitiesOf(opponents, game.Services.Effects));
        Assert.Empty(Payment.AbilitiesOf(rishkar, game.Services.Effects));
        var ability = Assert.Single(Payment.AbilitiesOf(yours, game.Services.Effects));
        Assert.Equal(Green, ability.ManaGenerated);
        Assert.Same(yours, ability.Source);
        Assert.Same(payer, ability.Controller);

        var elf = game.Place(payer, "Llanowar Elves", ZoneType.Hand);
        if (seats == 2) game.Script(payer).QueueManaFrom(yours);
        else game.SetAgent(payer, new BotPlayerAgent(payer, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 349)));
        Assert.True(await game.CastAsync(payer, elf));
        Assert.Equal(ZoneType.Stack, elf.Zone);
        Assert.True(yours.IsTapped);
        Assert.True(payer.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, elf.Zone);
    }

    [Fact]
    public async Task AnEntryCanChooseRishkarAndTheTapAbilityStillNeedsAnEstablishedCreature()
    {
        using var game = new TestGame();
        var rishkar = (Permanent)game.Place(game.Alice, Rishkar, ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        game.Script(game.Alice).QueueTargets([rishkar]);
        Assert.True(await game.CastAsync(game.Alice, rishkar));
        await game.ResolveAsync();

        Assert.Equal(1, rishkar.Counters.Count(CounterType.PlusOnePlusOne));
        var granted = AssertGreen(game, rishkar, game.Alice);
        Assert.False(granted.CanActivate());
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(rishkar, granted)));
        Assert.False(rishkar.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);

        rishkar.ClearSummoningSickness();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(rishkar, granted)));
        Assert.True(rishkar.IsTapped);
        var unit = Assert.Single(game.Alice.ManaPool.Units);
        Assert.Equal(ManaColor.Green, unit.Color);
        Assert.Equal(rishkar.Ref, unit.Source);
    }

    [Fact]
    public async Task AChargeCounterQualifiesOnlyWhileTheCreatureAndSourceKeepTheGrant()
    {
        using var game = new TestGame();
        var rishkar = await EnterWithNoCounterTargets(game, game.Alice);
        var yours = (Permanent)game.Place(game.Alice, "Ornithopter");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var relic = (Permanent)game.Place(game.Alice, "Bone Saw");
        CountersService.Add(theirs, CounterType.Charge);
        CountersService.Add(relic, CounterType.Charge);
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));

        CountersService.Add(yours, CounterType.Charge);
        AssertGreen(game, yours, game.Alice);
        Assert.Empty(Payment.AbilitiesOf(theirs, game.Services.Effects));
        Assert.Empty(Payment.AbilitiesOf(relic, game.Services.Effects));
        Assert.Equal(0, yours.Counters.Count(CounterType.PlusOnePlusOne));

        var transfer = ControlEffects.Gain(rishkar, game.Bob);
        game.Services.Effects.Register(transfer);
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));
        AssertGreen(game, theirs, game.Bob);
        var takeRecipient = ControlEffects.Gain(yours, game.Bob);
        game.Services.Effects.Register(takeRecipient);
        AssertGreen(game, yours, game.Bob);
        game.Services.Effects.Unregister(transfer);
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));
        Assert.Empty(Payment.AbilitiesOf(theirs, game.Services.Effects));
        game.Services.Effects.Unregister(takeRecipient);
        AssertGreen(game, yours, game.Alice);

        var retype = TypeEffects.NotACreature(yours);
        game.Services.Effects.Register(retype);
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));
        game.Services.Effects.Unregister(retype);
        yours.ClearSummoningSickness();
        var captured = AssertGreen(game, yours, game.Alice);

        var losesAbility = AbilityEffects.LoseAll(rishkar);
        game.Services.Effects.Register(losesAbility);
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(yours, captured)));
        Assert.False(yours.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        game.Services.Effects.Unregister(losesAbility);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            yours, AssertGreen(game, yours, game.Alice))));
        Assert.True(yours.IsTapped);
        Assert.Equal(yours.Ref, Assert.Single(game.Alice.ManaPool.Units).Source);
        CountersService.Remove(yours, CounterType.Charge);
        Assert.Empty(Payment.AbilitiesOf(yours, game.Services.Effects));
    }

    [Fact]
    public async Task APlanCapturedBeforeTheLastCounterIsRemovedCanPayOnlyAfterACounterReturns()
    {
        using var game = new TestGame();
        var rishkar = await EnterWithNoCounterTargets(game, game.Alice);
        var recipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        recipient.ClearSummoningSickness();
        CountersService.Add(recipient, CounterType.Charge);
        game.AddMana(game.Alice, "W");
        var spell = game.Place(game.Alice, "Runeclaw Bear", ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, "1G", spell);
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.Equal(recipient.Ref, Assert.Single(plan.Activations).Source);
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));
        var floating = Assert.Single(game.Alice.ManaPool.Units);
        var life = game.Alice.LifeTotal;

        CountersService.Remove(recipient, CounterType.Charge);

        Assert.Empty(recipient.Counters.All);
        Assert.Empty(Payment.AbilitiesOf(recipient, game.Services.Effects));
        Assert.NotNull(request.Check(PaymentAnswer.Of(plan)));
        Assert.False((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.False(recipient.IsTapped);
        Assert.Equal(floating, Assert.Single(game.Alice.ManaPool.Units));
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, rishkar.Zone);
        Assert.Equal(ZoneType.Hand, spell.Zone);

        CountersService.Add(recipient, CounterType.PlusOnePlusOne);

        Assert.Null(request.Check(PaymentAnswer.Of(plan)));
        game.Script(game.Alice).QueueMana(_ => PaymentAnswer.Of(plan));
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(recipient.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Stack, spell.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheGrantThatSurvivesThePaymentCanBeUsed(bool changeControl)
    {
        using var game = new TestGame();
        var rishkar = await EnterWithNoCounterTargets(game, changeControl ? game.Bob : game.Alice);
        var donor = changeControl ? (Permanent)game.Place(game.Alice, "Wind Drake") : rishkar;
        if (changeControl)
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(rishkar, game.Alice, donor));
        var recipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        recipient.ClearSummoningSickness();
        CountersService.Add(recipient, CounterType.Charge);
        var original = AssertGreen(game, recipient, game.Alice);

        game.Script(game.Alice).QueueTargets([]);
        var copy = Assert.Single(TokenFactory.CreateCopies(rishkar, game.Alice, zones: game.Services.Zones,
            except: new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary])));
        await game.ResolveAsync();
        var abilities = Payment.AbilitiesOf(recipient, game.Services.Effects).ToList();
        Assert.Equal(2, abilities.Count);
        Assert.All(abilities, ability => Assert.Equal(Green, ability.ManaGenerated));
        var originalIndex = abilities.IndexOf(original);
        Assert.InRange(originalIndex, 0, 1);

        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var white = Payment.AbilitiesOf(altar, game.Services.Effects).ToList()
            .FindIndex(ability => ability.ManaGenerated == ManaCost.Parse("W"));
        Assert.True(white >= 0);
        var sacrifice = new ManaAbilityUse(altar.Ref, white) { CostObjects = [donor] };
        var originalTap = new ManaAbilityUse(recipient.Ref, originalIndex);
        var copyTap = new ManaAbilityUse(recipient.Ref, 1 - originalIndex);
        var spell = game.Place(game.Alice, "Runeclaw Bear", ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, "1G", spell);
        Assert.NotNull(request.Check(PaymentAnswer.Of(request.PlanWith([sacrifice, originalTap]))));
        Assert.Null(request.Check(PaymentAnswer.Of(request.PlanWith([sacrifice, copyTap]))));

        game.Script(game.Alice).QueueMana(actual => PaymentAnswer.Of(actual.PlanWith([sacrifice, copyTap])));
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Graveyard, donor.Zone);
        Assert.Equal(changeControl ? ZoneType.Battlefield : ZoneType.Graveyard, rishkar.Zone);
        if (changeControl) Assert.Same(game.Bob, rishkar.Controller);
        Assert.Equal(ZoneType.Battlefield, copy.Zone);
        Assert.True(recipient.IsTapped);
        AssertGreen(game, recipient, game.Alice);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Stack, spell.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConditionalKeywordGrantsDoNotStopEstablishedCreaturesPaying(bool landFirst)
    {
        using var game = new TestGame();
        await EnterWithNoCounterTargets(game, game.Alice);
        game.Place(game.Alice, "Innkeeper's Talent");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, landFirst ? "Forest" : "Hill Giant");
        foreach (var source in new[] { bear, other })
        {
            source.ClearSummoningSickness();
            CountersService.Add(source, CounterType.PlusOnePlusOne);
        }
        var spell = game.Place(game.Alice, "Runeclaw Bear", ZoneType.Hand);
        if (landFirst)
            game.Script(game.Alice).QueueMana(request => PaymentAnswer.Of(request.PlanWith(
                [new ManaAbilityUse(other.Ref, 0), new ManaAbilityUse(bear.Ref, 0)])));

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(bear.IsTapped);
        Assert.True(other.IsTapped);
        Assert.Equal(ZoneType.Stack, spell.Zone);
    }

    [Theory]
    [InlineData(8, 8, "8GGG", null)]
    [InlineData(8, 10, "9GG", null)]
    [InlineData(5, 5, "5GGG", "Reflecting Pool")]
    [InlineData(8, 10, "9GG", "Reflecting Pool")]
    [InlineData(8, 10, "9GG", "Exotic Orchard")]
    [InlineData(8, 8, "8RRRR", "Fire-Lit Thicket")]
    public Task IndependentManaGrantsKeepThePaymentSearchBounded(int creatures, int lands, string cost, string? extraLand) =>
        AssertBoundedGrantPayment(creatures, lands, cost, extraLand, treasure: false);

    [Fact]
    public async Task ATrackedLandAndTreasureKeepIndependentGrantsBounded()
    {
        await AssertBoundedGrantPayment(5, 5, "10GG", "Reflecting Pool", treasure: true);
        await AssertBoundedGrantPayment(8, 10, "18GG", "Reflecting Pool", treasure: true);
    }

    private static async Task AssertBoundedGrantPayment(int creatures, int lands, string cost, string? extraLand, bool treasure)
    {
        using var game = new TestGame();
        await EnterWithNoCounterTargets(game, game.Alice);
        foreach (var name in new[] { "Grizzly Bears", "Hill Giant", "Wind Drake", "Air Elemental",
                     "Runeclaw Bear", "Craw Wurm", "Trained Armodon", "Serra Angel" }.Take(creatures))
        {
            var creature = (Permanent)game.Place(game.Alice, name);
            creature.ClearSummoningSickness();
            CountersService.Add(creature, CounterType.PlusOnePlusOne);
        }
        var landNames = new[] { "Forest", "Island", "Mountain" };
        for (var i = 0; i < lands; i++) game.Place(game.Alice, landNames[i % landNames.Length]);
        var extra = extraLand is null ? null : game.Place(game.Alice, extraLand);
        if (extraLand == "Exotic Orchard") game.Place(game.Bob, "Island");
        var token = treasure ? TokenFactory.CreateTreasure(game.Alice, game.Services.Zones) : null;

        var request = TestPayments.Request(game.Alice, cost);
        ManaPaymentResolver.ResetSearchStates();
        PaymentPlan plan;
        if (token is null) plan = Assert.IsType<PaymentPlan>(request.Proposal);
        else
        {
            var resolver = new ManaPaymentResolver(game.Services.Effects);
            Assert.True(resolver.TrySelectSourcesAllowing(game.Alice, ManaCost.Parse(cost),
                ability => ReferenceEquals(ability.Source, token), out var selected));
            Assert.Contains(token, selected.Sources);
            Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 0, 1_024);
            ManaPaymentResolver.ResetSearchStates();
            plan = Payment.PlanFrom(request.Cost, request.Context, selected.Sources);
        }
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 0, 1_024);
        if (extraLand == "Fire-Lit Thicket") Assert.Contains(plan.Activations, step => step.Source == extra!.Ref);
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
    }

    [Fact]
    public async Task APlanCannotRelyOnHasteAfterTheGrantBecomesUncertain()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Island");
        await EnterWithNoCounterTargets(game, game.Alice);
        var fervor = (Permanent)game.Place(game.Alice, "Fervor");
        var bear = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        CountersService.Add(bear, CounterType.Charge);
        Assert.True(bear.HasSummoningSickness);
        Assert.True(AssertGreen(game, bear, game.Alice).CanActivate());

        var attached = (Permanent)game.Place(game.Bob, "Sol Ring");
        attached.AttachTo(fervor);
        var condition = ObjectFilter.OnTheBattlefield(ObjectFilter.Named(land.Name) & ObjectFilter.Tapped)
            & (new ObjectFilter.ALibraryIsAtMost(9999) | ObjectFilter.Any);
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(new AttachedToSelector(condition), new LayerPart.Abilities(AbilityChange.RemoveAll)),
            Layer.Abilities, attached));

        var request = TestPayments.Request(game.Alice, "UG");
        var invalid = request.PlanWith([new ManaAbilityUse(land.Ref, 0), new ManaAbilityUse(bear.Ref, 0)]);
        Assert.NotNull(request.Check(PaymentAnswer.Of(invalid)));
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.Equal([bear.Ref, land.Ref], plan.Activations.Select(step => step.Source));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACompactProposalRetriesInOrderWhenALandTapEndsTheGrant(bool throughColor)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Island");
        await EnterWithNoCounterTargets(game, game.Alice);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bear.ClearSummoningSickness();
        CountersService.Add(bear, CounterType.Charge);
        var suppressor = (Permanent)game.Place(game.Bob, "Sol Ring");
        var landTapped = ObjectFilter.OnTheBattlefield(ObjectFilter.Named(land.Name) & ObjectFilter.Tapped);
        var bearer = ObjectFilter.Named(bear.Name);
        if (throughColor)
            game.Services.Effects.Register(ColorEffects.AddColors(suppressor, Selector.Permanents(bearer & landTapped), [ManaColor.Blue]));
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(suppressor,
            bearer & (throughColor ? ObjectFilter.Is(ManaColor.Blue) : landTapped)));
        var request = TestPayments.Request(game.Alice, "UG");
        Assert.NotNull(request.Check(PaymentAnswer.Of(request.PlanWith(
            [new ManaAbilityUse(land.Ref, 0), new ManaAbilityUse(bear.Ref, 0)]))));

        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.Equal([bear.Ref, land.Ref], plan.Activations.Select(step => step.Source));
        var named = request.PlanFrom([land, bear]);
        Assert.Equal([bear.Ref, land.Ref], named.Activations.Select(step => step.Source));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Empty(Payment.AbilitiesOf(bear, game.Services.Effects));
    }

    [Fact]
    public async Task CopiedTextGrantsManaIndependentlyAndAForkUsesItsOwnBearer()
    {
        using var game = new TestGame();
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var recipient = (Permanent)game.Place(game.Bob, "Hill Giant");
        recipient.ClearSummoningSickness();
        CountersService.Add(old, CounterType.Charge);
        CountersService.Add(recipient, CounterType.Charge);
        var source = await EnterWithNoCounterTargets(game, game.Alice);
        game.Script(game.Bob).QueueTargets([]);
        var copy = Assert.Single(TokenFactory.CreateCopies(source, game.Bob, zones: game.Services.Zones));
        await game.ResolveAsync();
        AssertGreen(game, old, game.Alice);
        AssertGreen(game, recipient, game.Bob);

        ScenarioKit.Leave(game, source);
        Assert.Empty(Payment.AbilitiesOf(old, game.Services.Effects));
        AssertGreen(game, recipient, game.Bob);
        var fork = SandboxGame.From(game.Players, new GameRandom(919), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var branchRecipient = (Permanent)fork.State.CardMap[recipient.InstanceId];
        var branchPayer = fork.State.PlayerMap[game.Bob];
        var ability = Assert.Single(Payment.AbilitiesOf(branchRecipient, fork.Game.Services.Effects));
        Assert.Same(branchRecipient, ability.Source);
        Assert.Same(branchPayer, ability.Controller);
        var request = TestPayments.Request(branchPayer, "G");
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context)).Paid);
        Assert.True(branchRecipient.IsTapped);
        Assert.False(recipient.IsTapped);

        ScenarioKit.Leave(game, copy);
        Assert.Empty(Payment.AbilitiesOf(recipient, game.Services.Effects));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("control")]
    [InlineData("haste")]
    public async Task PayingForASpellCannotUseAManaGrantAfterThePaymentLosesIt(string loses)
    {
        using var game = new TestGame();
        var rishkar = await EnterWithNoCounterTargets(game, game.Alice);
        var recipient = (Permanent)await game.EnterAsync(loses == "control" ? game.Bob : game.Alice, "Grizzly Bears");
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var donor = loses == "source" ? rishkar : (Permanent)game.Place(game.Alice, "Wind Drake");
        if (loses == "control")
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(recipient, game.Alice, donor));
        if (loses == "haste")
        {
            Assert.True(recipient.HasSummoningSickness);
            game.Services.Effects.Register(AbilityEffects.PermanentsHave(donor,
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl, GrantedAbility.Keyword("Haste")));
        }
        else recipient.ClearSummoningSickness();
        CountersService.Add(recipient, CounterType.Charge);
        Assert.True(AssertGreen(game, recipient, game.Alice).CanActivate());

        var bear = game.Place(game.Alice, "Runeclaw Bear", ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, "1G", bear);
        var white = Payment.AbilitiesOf(altar, game.Services.Effects).ToList()
            .FindIndex(ability => ability.ManaGenerated == ManaCost.Parse("W"));
        Assert.True(white >= 0);
        var sacrifice = new ManaAbilityUse(altar.Ref, white) { CostObjects = [donor] };
        var tap = new ManaAbilityUse(recipient.Ref, 0);
        var invalid = request.PlanWith([sacrifice, tap]);
        Assert.NotNull(request.Check(PaymentAnswer.Of(invalid)));
        Assert.False((await Payment.ExecuteAsync(request.Cost, invalid, request.Context, game.Context())).Paid);
        Assert.Equal(ZoneType.Battlefield, donor.Zone);
        Assert.False(recipient.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);

        game.Script(game.Alice).QueueMana(actual => PaymentAnswer.Of(actual.PlanWith([tap, sacrifice])));
        Assert.True(await game.CastAsync(game.Alice, bear));
        Assert.True(recipient.IsTapped);
        Assert.Equal(ZoneType.Graveyard, donor.Zone);
        Assert.Equal(ZoneType.Stack, bear.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    private static async Task<Permanent> EnterWithNoCounterTargets(TestGame game, Player controller)
    {
        game.Script(controller).QueueTargets([]);
        var rishkar = (Permanent)await game.EnterAsync(controller, Rishkar);
        await game.ResolveAsync();
        Assert.Empty(rishkar.Counters.All);
        return rishkar;
    }

    private static IManaAbility AssertGreen(TestGame game, Permanent recipient, Player controller)
    {
        var ability = Assert.Single(Payment.AbilitiesOf(recipient, game.Services.Effects));
        Assert.Equal(Green, ability.ManaGenerated);
        Assert.Same(recipient, ability.Source);
        Assert.Same(controller, ability.Controller);
        return ability;
    }
}
