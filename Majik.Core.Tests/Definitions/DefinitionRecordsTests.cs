using System.Collections;
using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Xunit;
using Majik.Core.Tests.Definitions.Cases;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// L5 (#4623) — the records of a definition: value equality for every one, constructors that
/// refuse impossible values, and the guards over what they hold.
/// </summary>
[Trait("Category", "Guard")]
public class DefinitionRecordsTests
{
    /// <summary>CR 603.10a, 400.7: a trigger that looks back at a move out of the battlefield holds nothing of a game, so
    /// a copy of the game carries its firing while it waits and while it is on the stack (#6048, #5972). A condition that
    /// captures its source does not.</summary>
    [Fact]
    public void ATriggerThatLooksBack_IsOneAGameCopyCarries()
    {
        using var game = new Majik.TestSupport.TestGame();
        var source = game.Place(game.Alice, "Grizzly Bears");
        var lookBack = DefinitionCases.Of<TriggerDef>()
            .SelectMany(c => c.Different().Prepend(c.Example())).Cast<TriggerDef>()
            .Select(def => (Def: def, Condition: def.Bind(source, game.Alice)))
            .Where(bound => bound.Condition.ZoneTiming == Majik.Core.Abilities.ZoneTriggerTiming.LookBack).ToList();

        lookBack.Should().NotBeEmpty("a dies trigger looks back");
        lookBack.Should().OnlyContain(bound => bound.Condition is Majik.Core.Abilities.ICopiableRulesTrigger,
            "a look-back condition is carried through a copy of the game");
    }

    public static IEnumerable<object[]> AllCases() => DefinitionCases.All.Keys.Select(type => new object[] { type.Name, type });

    /// <summary>Equal, equal in hash code and a new value each time (<see cref="RecordCase.OneInstance"/> excepted); the record it makes is
    /// the one its case is for (<see cref="DefinitionCases.Resolve"/>). Values that must differ and constructions that must be refused
    /// are the case's too.</summary>
    [Theory]
    [MemberData(nameof(AllCases))]
    public void EveryRecord_ComparesByValue(string name, Type type) =>
        DefinitionCases.Problems(type, DefinitionCases.All[type]).Should().BeEmpty(name);

    [Fact]
    public void ARecord_DiffersWhenOneThingInItDoes()
    {
        var a = CardDefinition.Creature("Name", "{1}{R}", 1, 2).WithKeyword("Flying").Build();

        a.Should().NotBe(CardDefinition.Creature("Name", "{1}{R}", 1, 2).WithKeyword("Reach").Build());
        a.Should().NotBe(CardDefinition.Creature("Name", "{1}{R}", 1, 3).WithKeyword("Flying").Build());
        a.Should().NotBe(CardDefinition.Creature("Name", "{1}{R}", 1, 2).WithKeyword("Flying").WithKeyword("Reach").Build());
        a.Should().NotBe(new CardDefinition("Name", Layout.Split, a.Faces));
        new EffectDef.Sequence(Seq.Of(
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), EffectDef.Grant(new Affected.ThisObject(), "Reach")))
            .Should().NotBe(new EffectDef.Sequence(Seq.Of(
                EffectDef.Grant(new Affected.ThisObject(), "Reach"), EffectDef.Grant(new Affected.ThisObject(), "Flying"))),
                "the order printed is part of the definition");
    }

    [Fact]
    public void ASeq_ComparesItsItemsInOrder_AndTheDefaultIsEmpty()
    {
        Seq.Of(1, 2).Equals(Seq.Of(1, 2)).Should().BeTrue();
        (Seq.Of(1, 2) == Seq.Of(1, 2)).Should().BeTrue();
        Seq.Of(1, 2).Equals(Seq.Of(2, 1)).Should().BeFalse("the order is part of it");
        Seq.Of(1, 2).Equals(Seq.Of(1)).Should().BeFalse();
        Seq.Of(1, 2).GetHashCode().Should().Be(Seq.Of(1, 2).GetHashCode());
        default(Seq<int>).Equals(Seq<int>.Empty).Should().BeTrue();
        default(Seq<int>).Count.Should().Be(0);
        Seq.Of("a", "b").Should().Equal("a", "b");
    }

    // ---- impossible values are refused ----

    [Fact]
    public void ImpossibleValues_AreRefusedByTheConstructor()
    {
        var two = Seq.Of(Mode("a"), Mode("b"));
        ((Action)(() => new EffectDef.Modal(2, 1, two))).Should().Throw<ArgumentException>("a minimum above the maximum");
        ((Action)(() => new EffectDef.Modal(1, 3, two))).Should().Throw<ArgumentException>("more modes chosen than there are");
        ((Action)(() => new EffectDef.Modal(1, 1, Seq.Of(Mode("a"))))).Should().Throw<ArgumentException>("a modal spell has modes");
        ((Action)(() => new CostDef.Sacrifice(Artifact(), 0, "nothing"))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => new CostDef.Discard(0))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => new EffectDef.Discard(0))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => new EffectDef.Sequence(Seq.Of<EffectDef>(EffectDef.Grant(new Affected.ThisObject(), "Flying")))))
            .Should().Throw<ArgumentException>("one step is not a sequence");
        ((Action)(() => EffectDef.Grant(new Affected.ThisObject()))).Should().Throw<ArgumentException>("no keyword");
        ((Action)(() => new EffectDef.GrantKeywords(new Affected.ThisObject(),
            Seq.Of(new AbilityDef.Keyword("Ward") { Value = 2 }), DurationDef.UntilEndOfTurn))).Should().Throw<ArgumentException>();
        ((Action)(() => new EffectDef.ModifyPt(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(1), DurationDef.Indefinite)))
            .Should().Throw<ArgumentException>("only until end of turn is built");
        ((Action)(() => new CardDefinition("Name", Layout.Normal, Seq<FaceDef>.Empty))).Should().Throw<ArgumentException>();
        ((Action)(() => new SpellDef(Seq.Of(TargetSpec.Target("target creature")), new EffectDef.Modal(1, 1, Seq.Of(Mode("a"), Mode("b"))))))
            .Should().Throw<ArgumentException>("a modal spell's targets are its modes'");
        var commander = new ConditionDef.YouControl(new ObjectFilter.IsCommander());
        ((Action)(() => new EffectDef.Modal(1, 2, two, new ModeLimit(commander, 2)))).Should().Throw<ArgumentException>("that limits nothing");
        ((Action)(() => new EffectDef.Modal(2, 2, two, new ModeLimit(commander, 1)))).Should().Throw<ArgumentException>("below the minimum");
        ((Action)(() => new EffectDef.Modal(0, 2, two, new ModeLimit(commander, 0)))).Should().Throw<ArgumentException>("no modes at all");
        ((Action)(() => new ModeLimit(new ConditionDef.AttackingAlone(), 1))).Should().Throw<ArgumentException>("it asks the source");
        ((Action)(() => new ModeLimit(new ConditionDef.AttackedWithTotalPower(6), 1))).Should().Throw<ArgumentException>("it asks an attack");
        ((Action)(() => new ModeLimit(new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other), 1)))
            .Should().Throw<ArgumentException>("a spell being cast has no 'another'");
    }

    private static FaceDef Face(params AbilityDef[] abilities) =>
        new(new PrintedFace("Name", "{W}", Seq.Of(CardType.Creature), Seq<CardSubtype>.Empty, Seq<CardSupertype>.Empty, 1, 1),
            new Seq<AbilityDef>(abilities));

    private static ActivatedAbilityDef ReadsTheChoice() => new(
        Seq<CostDef>.Empty, Seq<TargetSpec>.Empty,
        EffectDef.Grant(new Affected.Linked(new LinkDef.Chosen(ChoiceSlot.Creature)), "Flying"), TimingDef.AnyTime);

    [Fact]
    public void AReaderOfALink_NeedsExactlyOneSetterOfItsSlotOnTheSameFace()
    {
        ((Action)(() => Face(ReadsTheChoice()))).Should().Throw<ArgumentException>().WithMessage("*Creature*0*");
        ((Action)(() => Face(Choice(), Choice(), ReadsTheChoice()))).Should().Throw<ArgumentException>().WithMessage("*Creature*2*");
        ((Action)(() => Face(new AsEntersChoiceDef(ChoiceSlot.Color, ObjectFilter.Any, "Choose a color"), ReadsTheChoice())))
            .Should().Throw<ArgumentException>("a setter of another slot is not the setter");
        ((Action)(() => Face(Choice(), ReadsTheChoice()))).Should().NotThrow();
        ((Action)(() => Face(ReadsTheChoice(), Choice()))).Should().NotThrow("order does not matter, only the face");
    }

    // ---- what a definition holds ----

    [Fact]
    public void EveryTypeOfDefinitionData_IsInitOnly_AndHoldsNoGameObject()
    {
        var forbidden = new[] { typeof(Card), typeof(Player), typeof(Delegate), typeof(GameServices), typeof(Majik.Core.Zones.IZone) };
        var problems = new List<string>();
        foreach (var type in typeof(CardDefinition).Assembly.GetTypes().Where(t => typeof(IDefinitionData).IsAssignableFrom(t)))
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!field.IsInitOnly) problems.Add($"{type.Name}.{field.Name} is not init-only");
                foreach (var held in Held(field.FieldType))
                    if (forbidden.Any(f => f.IsAssignableFrom(held)))
                        problems.Add($"{type.Name}.{field.Name} holds {held.Name}");
            }
        }
        problems.Should().BeEmpty("a definition is data shared by every game and every copy of one");
    }

    private static IEnumerable<Type> Held(Type type)
    {
        yield return type;
        if (type.IsArray) foreach (var inner in Held(type.GetElementType()!)) yield return inner;
        if (type.IsGenericType)
            foreach (var argument in type.GetGenericArguments())
                foreach (var inner in Held(argument)) yield return inner;
    }

    // ---- layouts ----

    [Fact]
    public void EveryLayoutOfThePool_MapsToALayout_AndAnUnknownOneFails()
    {
        var layouts = EmbeddedCardRepository.Shared
            .Search(null, implementedOnly: false, limit: int.MaxValue)
            .Select(card => card.Layout).Distinct().ToList();

        layouts.Should().NotBeEmpty();
        foreach (var layout in layouts) ((Action)(() => Layouts.FromSeed(layout))).Should().NotThrow(layout);
        ((Action)(() => Layouts.FromSeed("a layout from the future"))).Should().Throw<ArgumentOutOfRangeException>();
        Layouts.FromSeed("normal").Should().Be(Layout.Normal);
        Layouts.FromSeed("modal_dfc").Should().Be(Layout.ModalDfc);
    }

    [Fact]
    public void ThePrintedFace_ProjectsToTheCopiableValues_WithColoursFromTheCostAndTheIndicator()
    {
        var face = new PrintedFace("Name", "{2}{R/G}{W}", Seq.Of(CardType.Creature), Seq.Of(CardSubtype.Human),
            Seq.Of(CardSupertype.Legendary), 2, 3, null, Seq.Of(ManaColor.Blue));

        var characteristics = face.ToCharacteristics();

        characteristics.Name.Should().Be("Name");
        characteristics.Power.Should().Be(2);
        characteristics.Toughness.Should().Be(3);
        characteristics.Colors.Should().BeEquivalentTo([ManaColor.Red, ManaColor.Green, ManaColor.White, ManaColor.Blue]);
        characteristics.Abilities.Should().BeEmpty("line 0 is the face without its abilities");
        characteristics.Types.Should().Contain(CardType.Creature);
        characteristics.Supertypes.Should().Contain(CardSupertype.Legendary);
    }
}
