using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 106.3, 608.2h: whether mana came from a Treasure is a fact about its
/// producing source as it was when the mana was made, recorded on the unit and
/// counted over the mana a cast spent (CR 601.2h).
/// </summary>
[OwnCardRows("land type effects alone leave the Treasure mana payment search on its single-read path")]
public sealed class TreasureManaInAGameTests
{
    private static ManaSpent SpentOn(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject.ManaSpent;

    private static Permanent Treasure(TestGame game, Player owner)
    {
        var treasure = (Permanent)Majik.Core.Tokens.TokenFactory.CreateTreasure(owner);
        if (treasure.Zone != ZoneType.Battlefield) game.Place(owner, treasure);
        return treasure;
    }

    private static async Task Tap(TestGame game, Player player, Permanent source, ManaColor color)
    {
        var ability = source.Abilities.OfType<IManaAbility>()
            .First(a => ManaCounts.Of(a.ManaGenerated)[color] > 0);
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
    }

    private static Card Bolt(TestGame game) => game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);

    private static async Task<ManaSpent> CastBolt(TestGame game)
    {
        var bolt = Bolt(game);
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        return SpentOn(game, bolt);
    }

    // A resolved-effect-free layer 4 grant: while `source` is on the battlefield,
    // the permanents matching `filter` are Treasure artifacts too.
    private static void MakeTreasures(TestGame game, Permanent source, ObjectFilter filter) =>
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(filter),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact], subtypes: [CardSubtype.Treasure]))),
            Layer.Type, source));

    [Fact]
    public async Task ASacrificedTreasure_IsCounted_AndAMountainIsNot()
    {
        using var game = new TestGame();
        var treasure = Treasure(game, game.Alice);
        await Tap(game, game.Alice, treasure, ManaColor.Red);
        treasure.Zone.Should().NotBe(ZoneType.Battlefield);

        var spent = await CastBolt(game);

        spent.Treasure.Should().Be(1);
        spent.Units.Should().ContainSingle().Which.Treasure.Should().BeTrue();

        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        await Tap(game, game.Alice, mountain, ManaColor.Red);
        (await CastBolt(game)).Treasure.Should().Be(0);
    }

    // CR 205.3, 613.1d: a printed nontoken Treasure.
    [Fact]
    public async Task APrintedTreasure_IsCounted()
    {
        using var game = new TestGame();
        var goldhound = (Permanent)game.Place(game.Alice, "Goldhound");
        await Tap(game, game.Alice, goldhound, ManaColor.Red);

        (await CastBolt(game)).Treasure.Should().Be(1);
    }

    // CR 707.2: a copy of a Treasure is a Treasure.
    [Fact]
    public async Task ACopyOfATreasure_IsCounted()
    {
        using var game = new TestGame();
        Treasure(game, game.Alice);
        game.Script(game.Alice).QueueFromPile(options => options.Single(c => c.Name == "Treasure Token"));
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Phyrexian Metamorph");
        CurrentCharacteristics.HasSubtype(copy, CardSubtype.Treasure).Should().BeTrue("it entered as a copy of the Treasure");
        await Tap(game, game.Alice, copy, ManaColor.Red);

        (await CastBolt(game)).Treasure.Should().Be(1);
    }

    // CR 608.2h: only what the source was when the mana was made counts, even
    // after the effect that made it a Treasure has ended.
    [Fact]
    public async Task ASourceThatWasATreasureWhenTapped_StaysCounted()
    {
        using var game = new TestGame();
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        var maker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        MakeTreasures(game, maker, ObjectFilter.Is(CardType.Land));
        await Tap(game, game.Alice, mountain, ManaColor.Red);
        game.Leave(maker, ZoneType.Graveyard);
        CurrentCharacteristics.HasSubtype(mountain, CardSubtype.Treasure).Should().BeFalse();

        (await CastBolt(game)).Treasure.Should().Be(1);
    }

    [Fact]
    public async Task ASourceThatBecomesATreasureAfterTapping_IsNotCounted()
    {
        using var game = new TestGame();
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        await Tap(game, game.Alice, mountain, ManaColor.Red);
        MakeTreasures(game, (Permanent)game.Place(game.Alice, "Grizzly Bears"), ObjectFilter.Is(CardType.Land));

        (await CastBolt(game)).Treasure.Should().Be(0);
    }

    // CR 106.3, 400.7: a non-Treasure made one that sacrifices itself for its
    // mana: the last known information says what it was.
    [Fact]
    public async Task ATemporaryTreasureThatSacrificesItself_IsCounted()
    {
        using var game = new TestGame();
        var petal = (Permanent)game.Place(game.Alice, "Lotus Petal");
        MakeTreasures(game, (Permanent)game.Place(game.Alice, "Grizzly Bears"), ObjectFilter.Is(CardType.Artifact));
        await Tap(game, game.Alice, petal, ManaColor.Red);
        petal.Zone.Should().NotBe(ZoneType.Battlefield);

        (await CastBolt(game)).Treasure.Should().Be(1);
    }

    // The payment's projection and the live deposit must agree: the payment
    // matches units by equality, so a difference fails a valid plan.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APaymentThatSacrificesItsSource_PaysWithTheMarkedUnit(bool temporary)
    {
        using var game = new TestGame();
        Permanent source;
        if (temporary)
        {
            source = (Permanent)game.Place(game.Alice, "Lotus Petal");
            MakeTreasures(game, (Permanent)game.Place(game.Alice, "Grizzly Bears"), ObjectFilter.Is(CardType.Artifact));
        }
        else source = Treasure(game, game.Alice);
        var offered = new List<bool>();
        var planned = new List<bool>();
        game.Script(game.Alice).QueueMana(request =>
        {
            offered.AddRange(Majik.Core.Payments.Payment.Offers(request.Cost, request.Context)
                .Where(o => o.Source == source).SelectMany(o => o.Makes).Select(u => u.Treasure));
            var plan = request.PlanFrom([source]);
            planned.AddRange(plan.Assignments.Select(x => x.Unit.Treasure));
            return Majik.Core.Payments.PaymentAnswer.Of(plan);
        });

        (await CastBolt(game)).Treasure.Should().Be(1);

        offered.Should().NotBeEmpty().And.OnlyContain(marked => marked);
        planned.Should().Equal(true);
    }

    // The type effect's source is sacrificed earlier in the same payment, so the
    // lands tapped after it are no longer Treasures.
    [Fact]
    public async Task ATypeEffectEndedByAnEarlierSacrifice_PaysAsTheSourcesThenAre()
    {
        using var game = new TestGame();
        var petal = (Permanent)game.Place(game.Alice, "Lotus Petal");
        var mountains = Enumerable.Range(0, 3).Select(_ => (ICard)game.Place(game.Alice, "Mountain")).ToArray();
        MakeTreasures(game, petal, ObjectFilter.Is(CardType.Land));
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Script(game.Alice).QueueManaFrom([petal, .. mountains]);

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();

        var spent = SpentOn(game, giant);
        spent.Total.Should().Be(4);
        spent.Treasure.Should().Be(0);
    }

    // CR 601.2h: a plan that names a unit the payer does not have is refused.
    [Fact]
    public async Task APlanNamingTheUnitWithTheWrongMark_IsRefused()
    {
        using var game = new TestGame();
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        var shot = game.Place(game.Alice, "Gut Shot", ZoneType.Hand);
        bool? stale = null;
        game.Script(game.Alice).QueueMana(request =>
        {
            var plan = Majik.Core.Payments.Payment.Propose(request.Cost, request.Context)!;
            var wrong = plan with
            {
                Assignments = plan.Assignments
                    .Select(a => a with { Unit = a.Unit with { Treasure = false } }).ToImmutableArray(),
            };
            stale = Majik.Core.Payments.Payment.Validate(request.Cost, wrong, request.Context).IsValid;
            return Majik.Core.Payments.PaymentAnswer.Of(plan);
        });

        (await game.CastAsync(game.Alice, shot, game.Bob)).Should().BeTrue();

        stale.Should().BeFalse();
        SpentOn(game, shot).Treasure.Should().Be(1);
    }

    // CR 106.6: a unit with a restriction counts when legally spent.
    [Fact]
    public async Task ARestrictedUnit_KeepsTheFlag()
    {
        using var game = new TestGame();
        var ziggurat = (Permanent)game.Place(game.Alice, "Ancient Ziggurat");
        MakeTreasures(game, (Permanent)game.Place(game.Alice, "Grizzly Bears"), ObjectFilter.Is(CardType.Land));
        await Tap(game, game.Alice, ziggurat, ManaColor.Green);
        (await game.CastAsync(game.Alice, Bolt(game), game.Bob)).Should().BeFalse("the mana is for creature spells");
        game.Alice.ManaPool.Units.Should().ContainSingle().Which.Treasure.Should().BeTrue();
        game.AddMana(game.Alice, "1");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);

        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        SpentOn(game, bears).Treasure.Should().Be(1);
    }

    // CR 106.3: Goldspan grants two mana per Treasure; both units are marked.
    [Fact]
    public async Task AGrantedAbility_MarksEveryUnitItMakes()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Goldspan Dragon");
        var treasure = Treasure(game, game.Alice);
        var ability = Majik.Core.Payments.Payment.AbilitiesOf(treasure, layers: null)
            .First(a => a.ManaGenerated.Red == 2);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(treasure, ability))).Should().BeTrue();

        game.Alice.ManaPool.Units.Should().HaveCount(2).And.OnlyContain(u => u.Treasure);
    }

    // CR 106.12a, 605.1b: a bonus from a triggered ability belongs to its own
    // source, not to the Treasure that was tapped.
    [Fact]
    public async Task ATriggeredBonus_IsFromItsOwnSource()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Roxanne, Starfall Savant");
        var treasure = Treasure(game, game.Alice);
        await Tap(game, game.Alice, treasure, ManaColor.Red);

        var units = game.Alice.ManaPool.Units;
        units.Should().HaveCount(2);
        units.Count(u => u.Treasure).Should().Be(1);
    }

    // CR 106.4, 601.2h: only the mana spent on the spell counts; the mana that
    // funded a filter's activation does not.
    [Fact]
    public async Task ASignetFundedWithTreasureMana_SpendsNoTreasureMana()
    {
        using var game = new TestGame();
        var signet = (Permanent)game.Place(game.Alice, "Boros Signet");
        var treasure = Treasure(game, game.Alice);
        await Tap(game, game.Alice, treasure, ManaColor.White);
        var mana = signet.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(signet, mana))).Should().BeTrue();
        var piker = game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);

        (await game.CastAsync(game.Alice, piker)).Should().BeTrue();

        SpentOn(game, piker).Treasure.Should().Be(0);
    }

    [Fact]
    public async Task ASeparateTreasureUnitSpentWithASignetsOutput_CountsOnce()
    {
        using var game = new TestGame();
        var signet = (Permanent)game.Place(game.Alice, "Boros Signet");
        game.AddMana(game.Alice, "1");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            signet, signet.Abilities.OfType<IManaAbility>().Single()))).Should().BeTrue();
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        game.AddMana(game.Alice, "1");
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();

        var spent = SpentOn(game, giant);
        spent.Total.Should().Be(4);
        spent.Treasure.Should().Be(1);
    }

    // CR 614: a replacement that changes the amount or type keeps the producer.
    [Fact]
    public async Task AReplacedProduction_KeepsTheProducer()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Damping Sphere");
        var tomb = (Permanent)game.Place(game.Alice, "Ancient Tomb");
        MakeTreasures(game, (Permanent)game.Place(game.Alice, "Grizzly Bears"), ObjectFilter.Is(CardType.Land));
        await Tap(game, game.Alice, tomb, ManaColor.Colorless);

        game.Alice.ManaPool.Units.Should().ContainSingle().Which.Treasure.Should().BeTrue();
    }

    // CR 106.3, 608.2h: an effect that adds mana after its Treasure source has
    // left reads the source as it last existed.
    [Fact]
    public void ADirectAddFromADepartedTreasure_IsMarked()
    {
        using var game = new TestGame();
        var treasure = Treasure(game, game.Alice);
        var source = treasure.Ref;
        game.Leave(treasure, ZoneType.Graveyard);

        using var scope = game.Game.EnterScope();
        game.Alice.AddManaToPool(ManaCost.Parse("{R}"), source, ManaDuration.Step);

        game.Alice.ManaPool.Units.Should().ContainSingle().Which.Treasure.Should().BeTrue();
    }

    // CR 734.1, 707: the flag is a value of the unit and the record, so a copy
    // of the game and an identical run keep it.
    [Fact]
    public async Task TheFlag_SurvivesACopyOfTheGame()
    {
        using var game = new TestGame();
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Green);
        await CastBolt(game);

        var (copy, state) = Majik.Core.Game.GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Context().TurnState, game.Services.Cards);

        state.Stack!.GetAll().OfType<Spell>().Single().ManaSpent.Treasure.Should().Be(1);
        copy.Players[0].ManaPool.Units.Should().ContainSingle().Which.Treasure.Should().BeTrue();
    }

    // CR 601.2h, 605.3a: the source's own cost ends the effect that made it a
    // Treasure, so it is none as it makes the mana. The proposal and the live
    // activation must agree: units the pool does not hold are not the ones spent.
    [Fact]
    public async Task ASourceWhoseOwnCostEndsItsTreasureType_IsNotCounted()
    {
        using var game = new TestGame();
        var tower = (Permanent)game.Place(game.Alice, "Phyrexian Tower");
        var maker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        MakeTreasures(game, maker, ObjectFilter.Is(CardType.Land));
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        var planned = new List<bool>();
        game.Script(game.Alice).QueueMana(request =>
        {
            var plan = request.PlanFrom([tower]);
            Majik.Core.Payments.Payment.Validate(request.Cost, plan, request.Context).IsValid.Should().BeTrue();
            planned.AddRange(plan.Assignments.Select(x => x.Unit.Treasure));
            return Majik.Core.Payments.PaymentAnswer.Of(plan);
        });

        (await game.CastAsync(game.Alice, stone)).Should().BeTrue();

        planned.Should().Equal(false, false);
        maker.Zone.Should().Be(ZoneType.Graveyard);
        tower.IsTapped.Should().BeTrue();
        SpentOn(game, stone).Total.Should().Be(2);
        SpentOn(game, stone).Treasure.Should().Be(0);
    }

    // CR 605.3a: tapping the source of the type effect for a cost does not end it.
    [Fact]
    public async Task ATypeEffectWhoseSourceIsOnlyTapped_StillMakesTreasures()
    {
        using var game = new TestGame();
        var drum = game.Place(game.Alice, "Springleaf Drum");
        var mountain = game.Place(game.Alice, "Mountain");
        var maker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        MakeTreasures(game, maker, ObjectFilter.Is(CardType.Land));
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        var planned = new List<ManaUnit>();
        game.Script(game.Alice).QueueMana(request =>
        {
            var plan = request.PlanFrom([drum, mountain]);
            planned.AddRange(plan.Units);
            return Majik.Core.Payments.PaymentAnswer.Of(plan);
        });

        (await game.CastAsync(game.Alice, stone)).Should().BeTrue();

        maker.IsTapped.Should().BeTrue();
        planned.Single(u => u.Source == ((Card)mountain).Ref).Treasure.Should().BeTrue();
        SpentOn(game, stone).Treasure.Should().Be(1);
    }

    // CR 400.7, 106.3: the source is blinked while its mana floats. The new object
    // says nothing about the mana the old one made, whichever of them is a Treasure.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASourceBlinkedWhileItsManaFloats_IsReadAsItWas(bool wasTreasure)
    {
        using var game = new TestGame();
        var elves = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var maker = (Permanent)game.Place(game.Alice, "Ornithopter");
        if (wasTreasure) MakeTreasures(game, maker, ObjectFilter.Is(CardType.Creature));
        var before = elves.Ref;
        await Tap(game, game.Alice, elves, ManaColor.Green);
        if (wasTreasure) game.Leave(maker, ZoneType.Graveyard);
        else MakeTreasures(game, maker, ObjectFilter.Is(CardType.Creature));
        game.AddMana(game.Alice, "W");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Cloudshift", ZoneType.Hand), elves)).Should().BeTrue();
        await game.ResolveAsync();
        elves.Zone.Should().Be(ZoneType.Battlefield);
        elves.Ref.Should().NotBe(before);
        CurrentCharacteristics.HasSubtype(elves, CardSubtype.Treasure).Should().Be(!wasTreasure);
        var other = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);

        (await game.CastAsync(game.Alice, other)).Should().BeTrue();

        SpentOn(game, other).From(before).Should().Be(1);
        SpentOn(game, other).Treasure.Should().Be(wasTreasure ? 1 : 0);
    }

    // CR 616.1, 106.3: two replacements whose order the player chooses. The
    // Treasure is gone when they are asked, and is still what made the mana.
    [Theory]
    [InlineData(ManaColor.White)]
    [InlineData(ManaColor.Green)]
    public async Task AReplacementThatAsks_KeepsTheProducer(ManaColor chosen)
    {
        using var game = new TestGame();
        var treasure = Treasure(game, game.Alice);
        game.Services.Replacements.Register(new ReplaceColoredMana(game.Alice, ManaColor.White));
        game.Services.Replacements.Register(new ReplaceColoredMana(game.Alice, ManaColor.Green));
        var asked = 0;
        var symbol = chosen == ManaColor.White ? "{W}" : "{G}";
        game.Services.Replacements.OrderChooser = (_, orders) =>
        {
            asked++;
            treasure.Zone.Should().NotBe(ZoneType.Battlefield);
            return orders.ToList().FindIndex(o => o.EndsWith(symbol, StringComparison.Ordinal));
        };
        await Tap(game, game.Alice, treasure, ManaColor.Red);

        asked.Should().Be(1);
        var unit = game.Alice.ManaPool.Units.Should().ContainSingle().Subject;
        unit.Color.Should().Be(chosen);
        unit.Treasure.Should().BeTrue();
    }

    // CR 601.2h: each cast counts only its own units of what one Treasure made.
    [Fact]
    public async Task ManaFromOneTreasureSpentOnTwoSpells_IsCountedOnEach()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Goldspan Dragon");
        var treasure = Treasure(game, game.Alice);
        var ability = Majik.Core.Payments.Payment.AbilitiesOf(treasure, layers: null).First(a => a.ManaGenerated.Red == 2);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(treasure, ability))).Should().BeTrue();

        (await CastBolt(game)).Treasure.Should().Be(1);
        (await CastBolt(game)).Treasure.Should().Be(1);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // CR 613: a payment projects the board for the mark only when an effect could
    // change it. Common type and control effects cannot, and must stay cheap.
    [Theory]
    [InlineData("Urborg, Tomb of Yawgmoth")]
    [InlineData("Blood Moon")]
    [InlineData("Dryad of the Ilysian Grove")]
    public void AnOrdinaryTypeEffect_NeedsNoSecondRead(string card)
    {
        using var game = new TestGame();
        game.Enter(game.Bob, card);
        var land = (Permanent)game.Place(game.Alice, "Mutavault");
        game.Services.Effects.Register(Majik.Core.Effects.TypeEffects.Animation(land, Majik.Core.Effects.CreatureTypes.AllSubtypes));
        Majik.Core.Payments.ManaPaymentState.HasTypeEffects(game.Alice).Should().BeTrue();
        Majik.Core.Payments.ManaPaymentState.TreasuresCanChange(game.Alice).Should().BeFalse();

        MakeTreasures(game, land, ObjectFilter.Is(CardType.Artifact));

        Majik.Core.Payments.ManaPaymentState.TreasuresCanChange(game.Alice).Should().BeTrue();
    }
}
