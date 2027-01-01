using FluentAssertions;
using FluentAssertions.Execution;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

public sealed class CharacteristicManaPaymentTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheWhiteVergeAbilityNeedsDryadWhenItIsActivated(bool vergeFirst, bool intrinsic)
    {
        using var game = new TestGame();
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var verge = (Permanent)game.Place(game.Alice, "Hushwood Verge");
        var dryad = game.Enter(game.Alice,
            "Dryad of the Ilysian Grove");
        using var scope = game.Game.EnterScope();
        CurrentCharacteristics.HasSubtype(verge, CardSubtype.Plains).Should().BeTrue();

        var mana = ManaCost.Parse("{W}{W}");
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var white = Payment.AbilitiesOf(verge, game.Services.Effects).OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("W") && (ability.GivenBy is not null) == intrinsic);
        var vergeUse = Use(game, verge, white);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [dryad] };
        var plan = Payment.PlanWith(total, context, vergeFirst ? [vergeUse, sacrifice] : [sacrifice, vergeUse]);

        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var named = resolver.PlanFor(game.Alice, mana, new SourceChoice([altar, verge]), ManaSpendContext.None,
            spendAsAnyColor: false, out _, out _);
        named.Should().NotBeNull().And.HaveCount(2);
        named![0].Source.Should().BeSameAs(verge);
        named[1].Source.Should().BeSameAs(altar);
        Payment.Offers(total, context).Should().Contain(offer => offer.Source == verge && offer.Use.Ability == vergeUse.Ability);

        Payment.Validate(total, plan, context).IsValid.Should().Be(vergeFirst);
        var paid = await Payment.ExecuteAsync(total, plan, context, game.Context());
        paid.Paid.Should().Be(vergeFirst);
        dryad.Zone.Should().Be(vergeFirst ? ZoneType.Graveyard : ZoneType.Battlefield);
        verge.IsTapped.Should().Be(vergeFirst);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartedLordCannotRaiseASurvivingCreatureToTheManaThreshold(bool altarFirst)
    {
        using var game = new TestGame();
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
        var elf = game.Place(game.Alice, new Creature("Elf witness", "", 2, 2, subtypes: [CardSubtype.Elf]));
        var gate = PowerGate(game);
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, power: 2));
        elf.GetEffectivePower().Should().Be(4);

        var total = TotalCost.OfMana(ManaCost.Parse("{W}{B}"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [lord] };
        var black = ManaAbilityUse.Of(gate, 0);
        var plan = Payment.PlanWith(total, context, altarFirst ? [sacrifice, black] : [black, sacrifice]);

        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(!altarFirst);
        elf.GetEffectivePower().Should().Be(altarFirst ? 4 : 2);
        elf.Zone.Should().Be(ZoneType.Battlefield);
        lord.Zone.Should().Be(altarFirst ? ZoneType.Battlefield : ZoneType.Graveyard);
        gate.IsTapped.Should().Be(!altarFirst);
    }

    [Fact]
    public async Task AControlDurationDoesNotBlockUnrelatedBasicLandMana()
    {
        using var game = new TestGame();
        var keeper = game.Place(game.Bob, "Sower of Temptation");
        var stolen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(stolen, game.Bob, keeper));
        stolen.Controller.Should().BeSameAs(game.Bob);
        var first = (Permanent)game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Forest");

        var total = TotalCost.OfMana(ManaCost.Parse("GG"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var plan = Payment.PlanWith(total, context, [ManaAbilityUse.Of(first, 0), ManaAbilityUse.Of(second, 0)]);

        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().BeTrue();
        first.IsTapped.Should().BeTrue();
        second.IsTapped.Should().BeTrue();
        stolen.Controller.Should().BeSameAs(game.Bob);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ACreatureOnlyAnimationDoesNotBlockIntrinsicLandMana(bool planeswalker, bool earthbend)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Permanent animated;
        if (planeswalker)
        {
            animated = game.Enter(game.Alice, KaitoBaneOfNightmaresFactory.Create(game.Alice, game.Services.Effects));
            CountersService.Add(animated, CounterType.Loyalty);
        }
        else
        {
            animated = game.Enter(game.Alice, RequiredCard.Build<Land>("Mutavault", game.Alice));
            game.AddMana(game.Alice, "C");
            (await game.ActivateAsync(game.Alice, animated.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
            await game.ResolveAsync();
        }
        animated.IsEffectivelyCreature().Should().BeTrue();
        if (earthbend)
        {
            var land = (Permanent)game.Place(game.Bob, "Underground Mortuary");
            TypeEffects.RegisterLandAnimation(game.Services.Effects, land, null, 2, 2, grantsHaste: true);
            land.IsEffectivelyCreature().Should().BeTrue();
        }

        var first = (Permanent)game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Forest");
        var mana = ManaCost.Parse("GG");
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        resolver.PlanFor(game.Alice, mana, new SourceChoice([first, second]), ManaSpendContext.None,
            spendAsAnyColor: false, out _, out _).Should().HaveCount(2);
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var plan = Payment.PlanWith(total, context, [ManaAbilityUse.Of(first, 0), ManaAbilityUse.Of(second, 0)]);
        Payment.Validate(total, plan, context).IsValid.Should().BeTrue();
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().BeTrue();
        first.IsTapped.Should().BeTrue();
        second.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Mutavault", "verge")]
    [InlineData("Kaito, Bane of Nightmares", "verge")]
    [InlineData("Mutavault", "dryad")]
    [InlineData("Kaito, Bane of Nightmares", "control")]
    [InlineData("Blinkmoth Nexus", "verge")]
    [InlineData("Blinkmoth Nexus", "dryad")]
    [InlineData("Blinkmoth Nexus", "control")]
    [InlineData("Inkmoth Nexus", "verge")]
    public async Task CreatureAnimationDoesNotPreventIndependentManaReads(string animation, string read)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (animation == "Kaito, Bane of Nightmares")
        {
            var walker = game.Enter(game.Alice, KaitoBaneOfNightmaresFactory.Create(game.Alice, game.Services.Effects));
            CountersService.Add(walker, CounterType.Loyalty);
            walker.IsEffectivelyCreature().Should().BeTrue();
        }
        else
        {
            var land = await AnimateLand(game, animation);
            land.IsEffectivelyCreature().Should().BeTrue();
            land.Tap();
        }

        if (read == "verge") ((Permanent)game.Place(game.Alice, "Forest")).Tap();
        if (read == "dryad")
            game.Enter(game.Alice, "Dryad of the Ilysian Grove");
        if (read == "control")
        {
            var keeper = game.Place(game.Bob, "Sower of Temptation");
            var stolen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(stolen, game.Bob, keeper));
            stolen.Controller.Should().BeSameAs(game.Bob);
        }

        var first = game.Place(game.Alice, read == "verge" ? "Hushwood Verge" : "Forest");
        var second = game.Place(game.Alice, read == "verge" ? "Hushwood Verge" : "Forest");
        var request = TestPayments.Request(game.Alice, read == "verge" ? "WW" : "GG");
        request.Abilities.Should().Contain(offer => offer.Source == first);
        var plan = request.Proposal;
        plan.Should().NotBeNull();
        plan!.Activations.Select(use => use.Source).Should().BeEquivalentTo([first.Ref, second.Ref]);
        request.Check(PaymentAnswer.Of(plan)).Should().BeNull();
        var spell = game.Place(game.Alice, read == "verge" ? "White Knight" : "Grizzly Bears", ZoneType.Hand);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Stack);
        ((Permanent)first).IsTapped.Should().BeTrue();
        ((Permanent)second).IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Mutavault", CardSubtype.Ninja)]
    [InlineData("Blinkmoth Nexus", CardSubtype.Blinkmoth)]
    [InlineData("Inkmoth Nexus", CardSubtype.Phyrexian)]
    public async Task TheProjectedLandGrantReadsTheEarlierCreatureChange(string animation, CardSubtype addedSubtype)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        // A cross-layer static enables the authoritative shared type pass in the live game.
        game.Place(game.Bob, "Bello, Bard of the Brambles");
        var grant = game.Place(game.Alice, new Artifact("Land grant", ""));
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(grant,
            ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(addedSubtype), CardSubtype.Plains));
        var land = await AnimateLand(game, animation);
        land.Tap();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Plains).Should().BeTrue();
        game.Place(game.Alice, "Hushwood Verge");
        game.Place(game.Alice, "Hushwood Verge");

        var request = TestPayments.Request(game.Alice, "WW");
        request.Proposal.Should().NotBeNull();
        request.Check(PaymentAnswer.Of(request.Proposal!)).Should().BeNull();
    }

    private static async Task<Permanent> AnimateLand(TestGame game, string name)
    {
        var land = (Permanent)game.Place(game.Alice, name);
        game.AddMana(game.Alice, "C");
        var animation = land.Abilities.OfType<IActivatedAbility>().First();
        (await game.ActivateAsync(game.Alice, animation)).Should().BeTrue();
        await game.ResolveAsync();
        return land;
    }

    [Fact]
    public async Task LosingAGrantedKeywordDoesNotUndoTheLandAnimation()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Bello, Bard of the Brambles");
        var village = (Permanent)game.Place(game.Alice, "Treetop Village");
        game.AddMana(game.Alice, "CG");
        (await game.ActivateAsync(game.Alice, village.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        village.HasEffectiveKeyword("Trample").Should().BeTrue();

        game.Services.Effects.Register(AbilityEffects.LoseAll(village));

        village.HasEffectiveKeyword("Trample").Should().BeFalse();
        CurrentCharacteristics.HasType(village, CardType.Land).Should().BeTrue();
        village.IsEffectivelyCreature().Should().BeTrue();
        CurrentCharacteristics.HasSubtype(village, CardSubtype.Ape).Should().BeTrue();
    }

    [Fact]
    public async Task IndependentForestsKeepTheirOutputBesideAnOpaqueCreatureOnlyChange()
    {
        using var game = new TestGame();
        var bearer = game.Place(game.Alice, new Artifact("Opaque animation", ""));
        game.Services.Effects.Register(new KaitoAnimateEffect(bearer, () => true));
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        game.Services.Effects.Register(TypeEffects.AddSubtype(forest, CardSubtype.Plains));
        var other = (Permanent)game.Place(game.Alice, "Forest");
        var request = TestPayments.Request(game.Alice, "GG");

        request.Proposal.Should().NotBeNull();
        request.CheckSources([forest, other]).Should().BeNull();
        request.Check(PaymentAnswer.Of(request.Proposal!)).Should().BeNull();
        (await Payment.ExecuteAsync(request.Cost, request.Proposal!, request.Context, game.Context())).Paid.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASeparateKnownWitnessCanSatisfyTheConditionBesideAnOpaqueOne(bool knownWitness)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var bearer = (Permanent)game.Place(you, "Wastes");
        bearer.Tap();
        game.Services.Effects.Register(new KaitoAnimateEffect(bearer, () => true));
        bearer.IsEffectivelyCreature().Should().BeTrue();
        if (knownWitness)
        {
            var land = (Permanent)game.Place(you, "Forest");
            game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
            land.IsEffectivelyCreature().Should().BeTrue();
            land.Tap();
        }
        var first = AddGatedSource("First black source");
        var other = AddGatedSource("Second black source");

        var request = TestPayments.Request(you, "BB");

        (request.Proposal is not null).Should().Be(knownWitness);
        (request.CheckSources([first, other]) is null).Should().Be(knownWitness);
        first.IsTapped.Should().BeFalse();
        other.IsTapped.Should().BeFalse();

        Permanent AddGatedSource(string name)
        {
            var source = (Permanent)game.Place(you, new Artifact(name, ""));
            var ability = new ManaAbility(source, you, ManaCost.Parse("B"),
                ManaRead.Controls(source, ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardType.Land)));
            source.AddAbility(ability);
            ability.CanActivate().Should().BeTrue();
            return source;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProjectedCreatureChangeSuppliesTheEarlierTypeFilterUntilItsSourceLeaves(bool aura)
    {
        using var game = new TestGame();
        // The cross-layer static enables the shared live pass for the layer-four dependency.
        game.Place(game.Bob, "Bello, Bard of the Brambles");
        var you = game.Alice;
        var wastes = (Permanent)game.Place(you, "Wastes");
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        var land = (Permanent)game.Place(you, "Darksteel Citadel");
        land.Tap();
        var grant = game.Place(you, new Enchantment("Creature lands grant", ""));
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(grant,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl, CardSubtype.Plains));
        var animator = (Permanent)(aura
            ? game.Place(you, "Ensoul Artifact")
            : game.Enter(you, "Oko, Thief of Crowns"));
        if (aura) animator.AttachTo(land);
        else game.Services.Effects.Register(new OkoBecomesElkTypeEffect(animator, land));

        // CR 613.6: losing the Aura's ability in layer six does not undo its layer-four effect.
        if (aura) game.Services.Effects.Register(AbilityEffects.LoseAll(animator));
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Plains).Should().BeTrue();
        var colorless = Use(game, wastes, wastes.Abilities.OfType<ManaAbility>().Single());
        var white = Use(game, verge, verge.Abilities.OfType<ManaAbility>().Single(a => a.ConditionRead?.BasicLandTypesOnly == true));
        var total = TotalCost.OfMana(ManaCost.Parse("CW"), ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var plan = Payment.PlanWith(total, context, [colorless, white]);
        Payment.Validate(total, plan, context).IsValid.Should().BeTrue();
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().BeTrue();

        wastes.Untap();
        verge.Untap();
        game.Leave(animator, ZoneType.Exile);
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Plains).Should().BeFalse();
        TestPayments.Request(you, "CW").CheckSources([wastes, verge]).Should().NotBeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task AVergeCanReadTheMinesPlainsOnlyWhileTheMineRemains(int counters)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        var mine = (Permanent)await game.EnterAsync(you, "Gemstone Mine");
        CountersService.Remove(mine, CounterType.Mining, 3 - counters);
        game.Services.Effects.Register(TypeEffects.AddSubtype(mine, CardSubtype.Plains));
        var black = Use(game, mine, mine.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Black == 1));
        var white = Use(game, verge, verge.Abilities.OfType<ManaAbility>().Single(a => a.ConditionRead?.BasicLandTypesOnly == true));
        var total = TotalCost.OfMana(ManaCost.Parse("BW"), ManaSpendContext.None);
        var context = PaymentContext.For(you);

        var mineFirst = Payment.PlanWith(total, context, [black, white]);
        Payment.Validate(total, mineFirst, context).IsValid.Should().Be(counters > 1);
        var vergeFirst = Payment.PlanWith(total, context, [white, black]);
        Payment.Validate(total, vergeFirst, context).IsValid.Should().BeTrue();
        var request = TestPayments.Request(you, "BW");
        request.CheckSources([mine, verge]).Should().BeNull();
        var named = request.PlanFrom([mine, verge]);
        if (counters == 1) named.Activations.Select(a => a.Source).Should().Equal(verge.Ref, mine.Ref);
        (await Payment.ExecuteAsync(total, named, context, game.Context())).Paid.Should().BeTrue();
        mine.Zone.Should().Be(counters == 1 ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProjectedConditionDeclinesLiveOnlyFilters(bool nested)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var gate = game.Place(game.Alice, new Artifact("Power gate", ""));
        var filter = ObjectFilter.YouControlAGreatestPowerCreature;
        if (nested) filter = ObjectFilter.Is(CardType.Creature) & filter;
        var ability = new ManaAbility(gate, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(gate, filter));
        gate.AddAbility(ability);
        ability.CanActivate().Should().BeTrue();

        var state = ManaPaymentState.Start(game.Alice)
            .Advance(forest.Abilities.OfType<ManaAbility>().Single(), ManaSpendContext.None).Single().After;
        state.Advance(ability, ManaSpendContext.None).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConditionUnsupportedByTheLiveReaderIsUnavailableInTheOpeningProposal(bool nested)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");
        game.Place(game.Alice, "Forest");
        var gate = game.Place(game.Alice, new Artifact("Mana gate", ""));
        var filter = ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControl);
        if (nested) filter = ObjectFilter.Is(CardType.Creature) & filter;
        var ability = new ManaAbility(gate, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(gate, filter));
        gate.AddAbility(ability);

        ability.CanActivate().Should().BeFalse();
        TestPayments.Request(game.Alice, "GB").Proposal.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SacrificingAControlDurationSourceReturnsThePowerWitnessBeforeTheNextActivation(bool altarFirst)
    {
        using var game = new TestGame();
        var keeper = game.Place(game.Alice, "Sower of Temptation");
        var stolen = (Permanent)game.Place(game.Bob, "Shivan Dragon");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(stolen, game.Alice, keeper));
        stolen.Controller.Should().BeSameAs(game.Alice);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var gate = PowerGate(game);

        var total = TotalCost.OfMana(ManaCost.Parse("WB"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [keeper] };
        var black = ManaAbilityUse.Of(gate, 0);
        var plan = Payment.PlanWith(total, context, altarFirst ? [sacrifice, black] : [black, sacrifice]);

        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(!altarFirst);
        stolen.Controller.Should().BeSameAs(altarFirst ? game.Alice : game.Bob);
        keeper.Zone.Should().Be(altarFirst ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    [Fact]
    public async Task AProjectedControlChangeCanGiveThePayerAQualifyingWitness()
    {
        using var game = new TestGame();
        var keeper = game.Place(game.Alice, "Sower of Temptation");
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(dragon, game.Bob, keeper));
        dragon.Controller.Should().BeSameAs(game.Bob);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var gate = PowerGate(game);
        gate.Abilities.OfType<ManaAbility>().Single().CanActivate().Should().BeFalse();

        var request = TestPayments.Request(game.Alice, "WB");
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [keeper] };
        var black = ManaAbilityUse.Of(gate, 0);
        var reversed = Payment.PlanWith(request.Cost, request.Context, [black, sacrifice]);
        Payment.Validate(request.Cost, reversed, request.Context).IsValid.Should().BeFalse();
        var plan = Payment.PlanWith(request.Cost, request.Context, [sacrifice, black]);
        Payment.Validate(request.Cost, plan, request.Context).IsValid.Should().BeTrue();
        dragon.Controller.Should().BeSameAs(game.Bob);

        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
        dragon.Controller.Should().BeSameAs(game.Alice);
        keeper.Zone.Should().Be(ZoneType.Graveyard);
        gate.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APrintedHexproofGrantChangesTheOrderingOfAnOtherwisePlainTap(bool otherTapped)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Creature witness;
        if (otherTapped)
        {
            game.Enter(game.Alice, "The Wandering Rescuer");
            witness = (Creature)game.Place(game.Alice, "Llanowar Elves");
        }
        else
        {
            witness = (Creature)game.Enter(game.Alice, "Paradise Druid");
        }
        witness.ClearSummoningSickness();
        witness.HasEffectiveKeyword("Hexproof").Should().Be(!otherTapped);
        var gate = game.Place(game.Alice, new Artifact("Hexproof gate", ""));
        gate.AddAbility(new ManaAbility(gate, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(gate,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("Hexproof"))));
        var green = Use(game, witness, witness.Abilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("G")));
        var black = ManaAbilityUse.Of(gate, 0);
        var request = TestPayments.Request(game.Alice, "GB");
        var named = request.PlanFrom([witness, gate]);
        named.Activations[0].Source.Should().Be((otherTapped ? (Permanent)witness : gate).Ref);

        var wrong = Payment.PlanWith(request.Cost, request.Context, otherTapped ? [black, green] : [green, black]);
        var correct = Payment.PlanWith(request.Cost, request.Context, otherTapped ? [green, black] : [black, green]);
        Payment.Validate(request.Cost, wrong, request.Context).IsValid.Should().BeFalse();
        witness.HasEffectiveKeyword("Hexproof").Should().Be(!otherTapped);
        (await Payment.ExecuteAsync(request.Cost, correct, request.Context, game.Context())).Paid.Should().BeTrue();
        witness.IsTapped.Should().BeTrue();
        witness.HasEffectiveKeyword("Hexproof").Should().Be(otherTapped);
    }

    // CR 601.2h, 700.9: a counter put on as a cost makes its creature modified, and an Equipment sacrificed for mana ends it.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PayingWithACounterOrAnEquipmentChangesWhatModifiedCreaturesHave(bool equipped, bool changeFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Temperamental Oozewagg");
        var witness = (Permanent)game.Place(game.Alice, equipped ? "Grizzly Bears" : "Wall of Roots");
        ManaAbilityUse change;
        if (equipped)
        {
            var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
            using (game.Game.EnterScope()) equipment.AttachTo(witness);
            change = ManaAbilityUse.Of(game.Place(game.Alice, "Krark-Clan Ironworks"), 0) with { CostObjects = [equipment] };
        }
        else change = ManaAbilityUse.Of(witness, 0);
        witness.HasEffectiveKeyword("Trample").Should().Be(equipped);
        var gate = game.Place(game.Alice, new Artifact("Trample gate", ""));
        gate.AddAbility(new ManaAbility(gate, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(gate,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("Trample"))));
        var black = ManaAbilityUse.Of(gate, 0);
        var request = TestPayments.Request(game.Alice, equipped ? "2B" : "GB");

        var plan = Payment.PlanWith(request.Cost, request.Context, changeFirst ? [change, black] : [black, change]);
        var check = Payment.Validate(request.Cost, plan, request.Context);

        check.IsValid.Should().Be(changeFirst != equipped, check.Text);
        witness.HasEffectiveKeyword("Trample").Should().Be(equipped);
        if (!equipped) request.PlanFrom([gate, witness]).Activations.Select(use => use.Source).Should().Equal(witness.Ref, gate.Ref);
        if (!check.IsValid) return;
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
        witness.HasEffectiveKeyword("Trample").Should().Be(!equipped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGraveyardPowerReadUsesTheKnownZoneButCannotPredictAnUncommittedMove(bool sacrificeFirst)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var witness = (Permanent)game.Place(you, new Creature("Graveyard witness", "", 1, 1));
        for (var i = 0; i < 4; i++) game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Services.Effects.Register(PtEffects.AnimatedPtFromGraveyardCreatures(witness));
        witness.GetEffectivePower().Should().Be(4);
        var gate = PowerGate(game);
        var feather = game.Place(you, new Creature("Sacrifice choice", "", 1, 1));
        var source = game.Place(you, sacrificeFirst ? "Phyrexian Altar" : "Plains");
        var first = sacrificeFirst ? ManaAbilityUse.Of(source, 0) with { CostObjects = [feather] } : ManaAbilityUse.Of(source, 0);
        var request = TestPayments.Request(you, "WB");
        var plan = Payment.PlanWith(request.Cost, request.Context, [first, ManaAbilityUse.Of(gate, 0)]);

        Payment.Validate(request.Cost, plan, request.Context).IsValid.Should().Be(!sacrificeFirst);
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().Be(!sacrificeFirst);
        feather.Zone.Should().Be(ZoneType.Battlefield);
        witness.GetEffectivePower().Should().Be(4);
        gate.IsTapped.Should().Be(!sacrificeFirst);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProjectedTapCanEnableOrDisableTheNextPowerRead(bool whileTapped)
    {
        using var game = new TestGame();
        var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
        var elf = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
        elf.ClearSummoningSickness();
        elf.AddAbility(new ManaAbility(elf, game.Alice, ManaCost.Parse("W")));
        var gate = PowerGate(game);
        if (whileTapped)
            game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, tappedOnly: true));
        else
        {
            game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf));
            game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, power: -1, toughness: -1, tappedOnly: true));
        }

        var mana = ManaCost.Parse("{W}{B}");
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var named = resolver.PlanFor(game.Alice, mana, new SourceChoice([elf, gate]), ManaSpendContext.None,
            spendAsAnyColor: false, out _, out _);
        named.Should().NotBeNull().And.HaveCount(2);
        named![0].Source.Should().BeSameAs(whileTapped ? (Permanent)elf : gate);

        var white = ManaAbilityUse.Of(elf, 0);
        var black = ManaAbilityUse.Of(gate, 0);
        var plan = Payment.PlanWith(total, context, whileTapped ? [white, black] : [black, white]);
        var reversed = Payment.PlanWith(total, context, whileTapped ? [black, white] : [white, black]);
        Payment.Validate(total, reversed, context).IsValid.Should().BeFalse();
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().BeTrue();
        elf.GetEffectivePower().Should().Be(whileTapped ? 4 : 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEnablingTapMayLeaveItsManaUnspent(bool land)
    {
        using var game = new TestGame();
        Permanent enabler;
        Permanent gate;
        int gateIndex;
        if (land)
        {
            game.Place(game.Bob, "Bello, Bard of the Brambles");
            var lord = game.Place(game.Alice, new Artifact("Land grant", ""));
            enabler = (Permanent)game.Place(game.Alice, "Wastes");
            gate = (Permanent)game.Place(game.Alice, "Hushwood Verge");
            game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(lord,
                ObjectFilter.Is(CardType.Land) & ObjectFilter.Tapped, CardSubtype.Plains));
            gateIndex = 1;
        }
        else
        {
            var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
            enabler = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
            enabler.ClearSummoningSickness();
            enabler.AddAbility(new ManaAbility(enabler, game.Alice, ManaCost.Parse("W")));
            game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, tappedOnly: true));
            gate = PowerGate(game);
            gateIndex = 0;
        }

        var mana = ManaCost.Parse(land ? "W" : "B");
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var explicitPlan = Payment.PlanWith(total, context, [ManaAbilityUse.Of(enabler, 0), ManaAbilityUse.Of(gate, gateIndex)]);
        Payment.Validate(total, explicitPlan, context).IsValid.Should().BeTrue();
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        resolver.ProblemWith(game.Alice, mana, [enabler, gate], ManaSpendContext.None, null, "the spell").Should().BeNull();
        resolver.OptionsFor(game.Alice, mana, ManaSpendContext.None, null, autoAvailable: true)
            .Sources.Select(option => option.Source).Should().BeEquivalentTo([enabler, gate]);
        var payable = Payment.IsPayable(total, context);
        var proposal = Payment.Propose(total, context);
        if (proposal is not null)
            proposal.Activations.Select(step => step.Source).Should().Equal(enabler.Ref, gate.Ref);
        (await Payment.ExecuteAsync(total, proposal ?? explicitPlan, context, game.Context())).Paid.Should().BeTrue();
        game.Alice.ManaPool.Units.Select(unit => unit.Color).Should().Equal(land ? ManaColor.Colorless : ManaColor.White);
        payable.Should().BeTrue();
        proposal.Should().NotBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEnablingCostWithoutATapSymbolMayLeaveItsManaUnspent(bool tapElves)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, tapElves ? "Heritage Druid" : "Wall of Roots");
        var enabler = ManaAbilityUse.Of(source, 0);
        Permanent gate;
        if (tapElves)
        {
            var lord = game.Place(you, new Creature("Elf lord", "", 1, 1));
            var witness = game.Place(you, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
            var helper = game.Place(you, new Creature("Elf helper", "", 1, 1, subtypes: [CardSubtype.Elf]));
            game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, tappedOnly: true));
            enabler = enabler with { CostObjects = [source, witness, helper] };
            gate = PowerGate(game);
        }
        else gate = CounterGate(game);

        var mana = ManaCost.Parse("B");
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var black = ManaAbilityUse.Of(gate, 0);
        var explicitPlan = Payment.PlanWith(total, context, [enabler, black]);
        var reversed = Payment.PlanWith(total, context, [black, enabler]);
        Payment.Validate(total, explicitPlan, context).IsValid.Should().BeTrue();
        Payment.Validate(total, reversed, context).IsValid.Should().BeFalse();
        (await Payment.ExecuteAsync(total, reversed, context, game.Context())).Paid.Should().BeFalse();
        you.ManaPool.IsEmpty.Should().BeTrue();
        gate.IsTapped.Should().BeFalse();

        using var assertions = new AssertionScope();
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        resolver.ProblemWith(you, mana, [source, gate], ManaSpendContext.None, null, "the spell").Should().BeNull();
        resolver.OptionsFor(you, mana, ManaSpendContext.None, null, autoAvailable: true)
            .Sources.Select(option => option.Source).Should().BeEquivalentTo([source, gate]);
        var named = resolver.PlanFor(you, mana, new SourceChoice([gate, source]), ManaSpendContext.None,
            spendAsAnyColor: false, out _, out _);
        named?.Select(ability => ability.Source).Should().Equal(source, gate);
        Payment.IsPayable(total, context).Should().BeTrue();
        var proposal = Payment.Propose(total, context);
        proposal?.Activations.Select(step => step.Source).Should().Equal(source.Ref, gate.Ref);
        (await Payment.ExecuteAsync(total, proposal ?? explicitPlan, context, game.Context())).Paid.Should().BeTrue();
        you.ManaPool.Units.Select(unit => unit.Color).Should().Equal(Enumerable.Repeat(ManaColor.Green, tapElves ? 3 : 1));
        gate.IsTapped.Should().BeTrue();
        source.IsTapped.Should().Be(tapElves);
        source.Counters.Count(CounterType.MinusZeroMinusOne).Should().Be(tapElves ? 0 : 1);
        named.Should().NotBeNull();
        proposal.Should().NotBeNull();
    }

    [Fact]
    public void ACounterCostCannotBeNamedWhenItLeavesOnlyUnneededManaAndEnablesNothing()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var wall = (Permanent)game.Place(you, "Wall of Roots");
        CountersService.Add(wall, CounterType.MinusZeroMinusOne);
        var gate = CounterGate(game);
        var mana = ManaCost.Parse("B");
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        resolver.OptionsFor(you, mana, ManaSpendContext.None, null, autoAvailable: true)
            .Sources.Select(option => option.Source).Should().Equal(gate);
        resolver.ProblemWith(you, mana, [wall, gate], ManaSpendContext.None, null, "the spell")
            .Should().BeOfType<ManaPaymentProblem>().Which.Kind.Should().Be(ManaPaymentProblemKind.SourceCannotPay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStableLandGrantDoesNotHideWhichIdenticalSourceEnablesAMutableGrant(bool alsoPaysCounter)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var wrong = (Permanent)game.Place(you, "Wastes");
        var witness = (Permanent)game.Place(you, "Wastes");
        CountersService.Add(witness, CounterType.Charge);
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        game.Enter(game.Bob, "Dryad of the Ilysian Grove");
        var lord = game.Place(you, new Artifact("Tap-sensitive land grant", ""));
        var affected = ObjectFilter.Is(CardType.Land) & (ObjectFilter.Tapped & ObjectFilter.HasCounters(CounterType.Charge));
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(lord, affected, CardSubtype.Plains));

        var wall = alsoPaysCounter ? (Permanent)game.Place(you, "Wall of Roots") : null;
        var total = TotalCost.OfMana(ManaCost.Parse(alsoPaysCounter ? "GW" : "W"), ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var white = ManaAbilityUse.Of(verge, 1);
        var wrongTap = ManaAbilityUse.Of(wrong, 0);
        ManaAbilityUse[] wrongOrder = wall is null ? [wrongTap, white] : [ManaAbilityUse.Of(wall, 0), wrongTap, white];
        Payment.Validate(total, Payment.PlanWith(total, context, wrongOrder), context).IsValid.Should().BeFalse();
        var proposal = Payment.Propose(total, context);
        proposal.Should().NotBeNull();
        var sources = proposal!.Activations.Select(step => step.Source).ToArray();
        ObjectRef[] expected = wall is null ? [witness.Ref, verge.Ref] : [witness.Ref, verge.Ref, wall.Ref];
        sources.Should().BeEquivalentTo(expected);
        Array.IndexOf(sources, witness.Ref).Should().BeLessThan(Array.IndexOf(sources, verge.Ref));
        (await Payment.ExecuteAsync(total, proposal, context, game.Context())).Paid.Should().BeTrue();
        wrong.IsTapped.Should().BeFalse();
        CurrentCharacteristics.HasSubtype(witness, CardSubtype.Plains).Should().BeTrue();
        you.ManaPool.Units.Select(unit => unit.Color).Should().Equal(ManaColor.Colorless);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CounterCostsCanEnableOrDisableAProjectedLandTypeRead(bool placesCounter, bool damage = false)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, new Land("Charged land"));
        if (damage) game.Enter(game.Bob, (Enchantment)NamedCardFactory.Create("Overabundance", game.Bob));
        else source.Tap();
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        game.Enter(game.Bob, "Dryad of the Ilysian Grove");
        var lord = game.Place(you, new Artifact("Counter-sensitive land grant", ""));
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(lord,
            ObjectFilter.Is(CardType.Land) & ObjectFilter.HasCounters(CounterType.Charge), CardSubtype.Plains));
        if (!placesCounter) CountersService.Add(source, CounterType.Charge);
        var price = placesCounter
            ? ManaAbilityCosts.PlacesCounter(CounterType.Charge, "place a charge counter", _ => CountersService.Add(source, CounterType.Charge))
            : ManaAbilityCosts.RemovesCounter(CounterType.Charge, "remove a charge counter", _ => CountersService.Remove(source, CounterType.Charge));
        source.AddAbility(new ManaAbility(source, you, ManaCost.Parse("C"),
            ManaRead.Cost(() => source.Counters.Count(CounterType.Charge) == (placesCounter ? 0 : 1)), price, tapsAsCost: damage)
        {
            OnceEachTurnLine = "Pay one charge cost for mana",
        });

        var total = TotalCost.OfMana(ManaCost.Parse(damage ? "CCWW" : "CW"), ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var change = ManaAbilityUse.Of(source, 0);
        var white = ManaAbilityUse.Of(verge, 1);
        var correct = placesCounter ? new[] { change, white } : new[] { white, change };
        var reversed = Payment.PlanWith(total, context, correct.Reverse().ToArray());

        Payment.Validate(total, reversed, context).IsValid.Should().BeFalse();
        var proposal = Payment.Propose(total, context);
        proposal.Should().NotBeNull();
        proposal!.Activations.Select(step => step.Source).Should().Equal(correct.Select(step => step.Source));
        (await Payment.ExecuteAsync(total, proposal, context, game.Context())).Paid.Should().BeTrue();
        source.Counters.Count(CounterType.Charge).Should().Be(placesCounter ? 1 : 0);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Plains).Should().Be(placesCounter);
        you.ManaPool.IsEmpty.Should().BeTrue();
        you.LifeTotal.Should().Be(damage ? 18 : 20);
    }

    [Fact]
    public async Task AStableLandReadStillAllowsACounterEnablerWhoseManaIsSpare()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var wall = (Permanent)game.Place(you, "Wall of Roots");
        wall.ClearSummoningSickness();
        wall.AddAbility(new ManaAbility(wall, you, ManaCost.Parse("B"),
            ManaRead.Counters(wall, CounterType.MinusZeroMinusOne, static count => count > 0)));
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        ((Permanent)game.Place(you, "Forest")).Tap();
        game.Enter(game.Bob, "Dryad of the Ilysian Grove");

        var cost = ManaCost.Parse("BW");
        var total = TotalCost.OfMana(cost, ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var counter = ManaAbilityUse.Of(wall, 0);
        var black = ManaAbilityUse.Of(wall, 1);
        var white = ManaAbilityUse.Of(verge, 1);
        var explicitPlan = Payment.PlanWith(total, context, [counter, black, white]);

        Payment.Validate(total, explicitPlan, context).IsValid.Should().BeTrue();
        Payment.Validate(total, Payment.PlanWith(total, context, [black, counter, white]), context).IsValid.Should().BeFalse();
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        resolver.ProblemWith(you, cost, [wall, verge], ManaSpendContext.None, null, "the spell").Should().BeNull();
        var proposal = Payment.Propose(total, context);
        proposal.Should().NotBeNull();
        proposal!.Activations.Where(step => step.Source == wall.Ref).Select(step => step.Ability).Should().Equal(0, 1);
        (await Payment.ExecuteAsync(total, proposal, context, game.Context())).Paid.Should().BeTrue();
        wall.Counters.Count(CounterType.MinusZeroMinusOne).Should().Be(1);
        you.ManaPool.Units.Select(unit => unit.Color).Should().Equal(ManaColor.Green);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task ASurplusCounterActivationCanBeNamedOnlyIfItsLaterOutputIsNeeded(bool dryad, bool counterNeeded)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var wall = (Permanent)game.Place(you, "Wall of Roots");
        wall.ClearSummoningSickness();
        var black = ManaCost.Parse("B");
        var doubleBlack = ManaCost.Parse("BB");
        wall.AddAbility(new ManaAbility(wall, you, ManaRead.Counters(wall, CounterType.MinusZeroMinusOne,
            count => count > 0 ? doubleBlack : black), canActivateCheck: null, printedManaGenerated: null, spendRestriction: null));
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        ((Permanent)game.Place(you, "Forest")).Tap();
        game.Place(game.Bob, "Island");
        if (dryad) game.Enter(game.Bob, "Dryad of the Ilysian Grove");
        else game.Enter(game.Bob, "Yavimaya, Cradle of Growth");

        var cost = ManaCost.Parse(counterNeeded ? "BBW" : "BW");
        var total = TotalCost.OfMana(cost, ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var proposal = Payment.Propose(total, context);
        proposal.Should().NotBeNull();
        proposal!.Activations.Where(step => step.Source == wall.Ref).Select(step => step.Ability)
            .Should().Equal(counterNeeded ? new[] { 0, 1 } : [1]);
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var problem = resolver.ProblemWith(you, cost, [wall, verge], ManaSpendContext.None, null, "the spell");
        if (counterNeeded)
        {
            resolver.OptionsFor(you, cost, ManaSpendContext.None, null, autoAvailable: true)
                .Sources.Select(option => option.Source).Should().BeEquivalentTo([wall, verge]);
            problem.Should().BeNull();
            (await Payment.ExecuteAsync(total, proposal, context, game.Context())).Paid.Should().BeTrue();
            wall.Counters.Count(CounterType.MinusZeroMinusOne).Should().Be(1);
            you.ManaPool.Units.Select(unit => unit.Color).Should().Equal(ManaColor.Green);
        }
        else
        {
            // Explicitly naming the source twice cannot force a useless extra activation.
            resolver.ProblemWith(you, cost, [wall, wall, verge], ManaSpendContext.None, null, "the spell").Should().NotBeNull();
            problem.Should().BeNull();
        }
    }

    // CR 605.3a, 613.2a. A token that only copies a creature can't change what another land taps for.
    // One that copies a permanent whose ability writes land types can, also when it becomes the copy later.
    [Theory]
    [InlineData("Dryad of the Ilysian Grove")]
    [InlineData("Prismatic Omen")]
    [InlineData("Urborg, Tomb of Yawgmoth")]
    [InlineData("Blood Moon")]
    public void OnlyACopiedTokenThatWritesLandTypesPutsALandsOwnManaInQuestion(string writer)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = (Permanent)game.Place(you, "Hushwood Verge");
        var bears = (Permanent)game.Game.CreateCard(you, "Grizzly Bears");
        var source = (Permanent)game.Game.CreateCard(you, writer);
        var tokens = TokenFactory.CreateCopies(bears, you, 3);
        bool InQuestion() => ManaPaymentState.HasTypeEffects(you, intrinsicLandManaOnly: true, intrinsicSource: land);

        InQuestion().Should().BeFalse("the tokens are copies of a creature with no static ability");
        var copy = CopyEffects.RegisterCopy(game.Services.Effects, tokens[0], source);
        InQuestion().Should().BeTrue("the token has become a copy of {0}", writer);
        game.Services.Effects.Unregister(copy);
        InQuestion().Should().BeFalse();
        TokenFactory.CreateCopies(source, you);
        InQuestion().Should().BeTrue("the new token is a copy of {0}", writer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALandKeepsTheManaATokenCopyOfDryadGivesItOnlyUntilThatTokenIsSacrificed(bool landFirst)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var altar = game.Place(you, "Phyrexian Altar");
        var forest = (Permanent)game.Place(you, "Forest");
        TokenFactory.CreateCopies((Permanent)game.Game.CreateCard(you, "Grizzly Bears"), you, 3);
        var dryad = TokenFactory.CreateCopies((Permanent)game.Game.CreateCard(you, "Dryad of the Ilysian Grove"), you).Single();
        using var scope = game.Game.EnterScope();

        var total = TotalCost.OfMana(ManaCost.Parse("{W}{W}"), ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var tap = Use(game, forest, Payment.AbilitiesOf(forest, game.Services.Effects).OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("W")));
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [dryad] };
        var plan = Payment.PlanWith(total, context, landFirst ? [tap, sacrifice] : [sacrifice, tap]);

        Payment.Validate(total, plan, context).IsValid.Should().Be(landFirst);
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(landFirst);
        forest.IsTapped.Should().Be(landFirst);
    }

    [Theory]
    [InlineData("grant")]
    [InlineData("land")]
    [InlineData("control")]
    public async Task ADepartureThatChangesTheLandReadStillConstrainsThePayment(string dependency)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        var source = dependency == "land"
            ? game.Place<Permanent>(you, new Land("Sacrificed Plains", subtypes: [CardSubtype.Plains]))
            : game.Place<Permanent>(you, new Artifact("Sacrificed support", ""));
        source.Tap();
        source.AddAbility(new ManaAbility(source, you, ManaCost.Parse("B"),
            ManaRead.Cost(() => source.Zone == ZoneType.Battlefield), _ => ManaAbilityCosts.SacrificeSource(source),
            tapsAsCost: false) { CostSacrificesOrDiscards = true, CostSacrificesOnlyItsSource = true });
        if (dependency == "grant")
        {
            ((Permanent)game.Place(you, "Island")).Tap();
            game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(source,
                ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl, CardSubtype.Plains));
        }
        else if (dependency == "control")
        {
            var plains = (Permanent)game.Place(game.Bob, "Plains");
            plains.Tap();
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(plains, you, source));
            plains.Controller.Should().BeSameAs(you);
        }

        if (dependency != "land")
        {
            var unrelated = game.Place(you, new Artifact("Unrelated support", ""));
            ManaPaymentState.HasTypeEffects(you, intrinsicLandManaOnly: true,
                knownDepartures: new HashSet<ICard> { unrelated }).Should().BeFalse();
            ManaPaymentState.HasTypeEffects(you, intrinsicLandManaOnly: true,
                knownDepartures: new HashSet<ICard> { source }).Should().BeTrue();
        }

        var total = TotalCost.OfMana(ManaCost.Parse("BW"), ManaSpendContext.None);
        var context = PaymentContext.For(you);
        var black = Use(game, source, source.Abilities.OfType<ManaAbility>().Single());
        var white = Use(game, verge, verge.Abilities.OfType<ManaAbility>().Single(a => a.ConditionRead?.BasicLandTypesOnly == true));
        var reverse = Payment.PlanWith(total, context, [black, white]);
        Payment.Validate(total, reverse, context).IsValid.Should().BeFalse();
        var request = TestPayments.Request(you, "BW");
        request.CheckSources([source, verge]).Should().BeNull();
        var named = request.PlanFrom([source, verge]);
        named.Activations.Select(a => a.Source).Should().Equal(verge.Ref, source.Ref);
        (await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid.Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        you.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APriceDoesNotOfferAnUnsupportedActivationCondition(bool supported)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");
        game.Place(game.Alice, "Forest");
        game.AddMana(game.Alice, "C");
        var source = game.Place(game.Alice, new Artifact("Priced mana gate", ""));
        var filter = ObjectFilter.Is(CardType.Creature) & (supported ? ObjectFilter.YouControl : ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControl));
        var ability = new ManaAbility(source, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(source, filter),
            ManaAbilityCosts.PayMana(ManaCost.Parse("1")));
        source.AddAbility(ability);
        var total = TotalCost.OfMana(ManaCost.Parse("B"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);

        ability.CanActivate().Should().Be(supported);
        Payment.IsPayable(total, context).Should().Be(supported);
        (Payment.Propose(total, context) is not null).Should().Be(supported);
        TestPayments.Request(game.Alice, "B").Abilities.Any(offer => offer.Source == source).Should().Be(supported);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheNextPowerReadSeesTheCounterThatWasPaid(bool counterFirst)
    {
        using var game = new TestGame();
        var elf = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3));
        CountersService.Add(elf, CounterType.PlusOnePlusOne);
        elf.AddAbility(new ManaAbility(elf, game.Alice, ManaCost.Parse("W"),
            ManaRead.Cost(() => elf.Counters.Count(CounterType.PlusOnePlusOne) > 0),
            ManaAbilityCosts.RemovesCounter(CounterType.PlusOnePlusOne, "remove a +1/+1 counter",
                _ => CountersService.Remove(elf, CounterType.PlusOnePlusOne)), tapsAsCost: false));
        var gate = PowerGate(game);

        var total = TotalCost.OfMana(ManaCost.Parse("{W}{B}"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var white = ManaAbilityUse.Of(elf, 0);
        var black = ManaAbilityUse.Of(gate, 0);
        var plan = Payment.PlanWith(total, context, counterFirst ? [white, black] : [black, white]);

        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(!counterFirst);
        elf.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counterFirst ? 1 : 0);
        gate.IsTapped.Should().Be(!counterFirst);
    }

    [Fact]
    public void AnOpaqueReservationStillLeavesItsPermanentAsACharacteristicWitness()
    {
        using var game = new TestGame();
        var land = game.Place(game.Alice, new Land("Opaque Plains"));
        var verge = (Permanent)game.Place(game.Alice, "Hushwood Verge");
        game.Services.Effects.Register(TypeEffects.AddSubtype(land, CardSubtype.Plains));

        var opaque = new ManaAbility(land, game.Alice, ManaCost.Parse("R"), null,
            ManaAbilityCosts.Other("opaque cost", _ => { }));
        var state = ManaPaymentState.Start(game.Alice).Advance(opaque, ManaSpendContext.None).Single().After;
        state.IsUnavailable(land).Should().BeTrue();
        var controlsPlains = ManaRead.ControlsSubtype(verge, CardSubtype.Plains);
        ((ManaRead<bool>)controlsPlains.Target!).In(state).Should().BeTrue();
        land.IsTapped.Should().BeFalse();
    }

    [Fact]
    public void AProjectedPowerConditionCannotConsultAnOpaqueLiveQuantity()
    {
        using var game = new TestGame();
        var elf = game.Place(game.Alice, new Creature("Elf witness", "", 0, 0));
        elf.DefinePowerToughness(CharacteristicPowerToughness.Each(_ => 4));
        var feeder = (Permanent)game.Place(game.Alice, "Forest");
        var gate = PowerGate(game);
        var ability = gate.Abilities.OfType<ManaAbility>().Single();

        ability.CanActivate().Should().BeTrue();
        var state = ManaPaymentState.Start(game.Alice)
            .Advance(feeder.Abilities.OfType<ManaAbility>().Single(), ManaSpendContext.None).Single().After;
        state.Advance(ability, ManaSpendContext.None).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AProjectedSwitchMovesBothTheValueAndItsUncertainty(bool opaquePower, bool switched)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var witness = game.Place(you, new Creature("Switch witness", "", opaquePower ? 5 : 1, opaquePower ? 2 : 5));
        witness.DefinePowerToughness(opaquePower
            ? new CharacteristicPowerToughness(Power: _ => 1)
            : new CharacteristicPowerToughness(Toughness: _ => 1));
        if (switched) game.Services.Effects.Register(PtEffects.SwitchPt(witness));
        witness.GetEffectivePower().Should().Be(switched && opaquePower ? 2 : 1);
        witness.GetEffectiveToughness().Should().Be(!switched && opaquePower ? 2 : 1);

        var forest = (Permanent)game.Place(you, "Forest");
        var gate = game.Place(you, new Artifact("Switch gate", ""));
        var filter = ObjectFilter.PowerAtLeast(opaquePower ? 2 : 4);
        var ability = new ManaAbility(gate, you, ManaCost.Parse("B"), ManaRead.Controls(gate, filter));
        gate.AddAbility(ability);
        var mayPay = opaquePower && switched;
        ability.CanActivate().Should().Be(mayPay);
        var request = TestPayments.Request(you, "GB");
        var ordered = request.PlanWith([ManaAbilityUse.Of(forest, 0), ManaAbilityUse.Of(gate, 0)]);

        (request.Proposal is not null).Should().Be(mayPay);
        (request.CheckSources([forest, gate]) is null).Should().Be(mayPay);
        Payment.Validate(request.Cost, ordered, request.Context).IsValid.Should().Be(mayPay);
        var prefix = ManaPaymentState.Start(you).Advance(Payment.AbilitiesOf(forest, game.Services.Effects).Single(), ManaSpendContext.None)
            .Single().After;
        var projected = prefix.CharacteristicView(Sublayer.PtSwitch, needsBoardFacts: true)!;
        projected.IsKnown(witness.Ref, CharacteristicSet.Power).Should().Be(opaquePower == switched);
        projected.IsKnown(witness.Ref, CharacteristicSet.Toughness).Should().Be(opaquePower != switched);
        (await Payment.ExecuteAsync(request.Cost, ordered, request.Context, game.Context())).Paid.Should().Be(mayPay);
        forest.IsTapped.Should().Be(mayPay);
        gate.IsTapped.Should().Be(mayPay);
        you.ManaPool.IsEmpty.Should().BeTrue();
    }

    private static Permanent PowerGate(TestGame game)
    {
        var artifact = game.Place(game.Alice, new Artifact("Power gate", ""));
        artifact.AddAbility(new ManaAbility(artifact, game.Alice, ManaCost.Parse("B"),
            ManaRead.Controls(artifact, ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4))));
        return artifact;
    }

    private static Permanent CounterGate(TestGame game)
    {
        var gate = game.Place(game.Alice, new Artifact("Counter gate", ""));
        gate.AddAbility(new ManaAbility(gate, game.Alice, ManaCost.Parse("B"),
            ManaRead.Controls(gate, ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasCounters(CounterType.MinusZeroMinusOne))));
        return gate;
    }

    private static ManaAbilityUse Use(TestGame game, Permanent source, IManaAbility ability)
    {
        var options = Payment.AbilitiesOf(source, game.Services.Effects);
        var index = Array.FindIndex(options.ToArray(), candidate => EffectiveManaAbilities.SameAbility(candidate, ability));
        index.Should().BeGreaterThanOrEqualTo(0);
        return ManaAbilityUse.Of(source, index);
    }
}
