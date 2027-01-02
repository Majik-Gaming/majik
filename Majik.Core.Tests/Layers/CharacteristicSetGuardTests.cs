using System.Reflection;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.Layers.LayerBoard;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// #4586 — <see cref="LayerEngine"/> does not try one part before another
/// (CR 613.8a) when what the other's layer lets it change
/// (<see cref="LayerPart.Changes"/>) is nothing the first reads
/// (<see cref="ObjectFilter.Reads"/>, <see cref="ViewSelector.Reads"/>,
/// <see cref="Quantity.Reads"/>, <see cref="LayerPart.Reads"/>). A set that says
/// too little would hide a dependency, so each kind is held to its set here,
/// both ways: it changes or reads nothing outside it, and everything in it.
/// A new kind fails these tests until it has a case.
/// </summary>
[Trait("Category", "LayerEngine")]
[Trait("Category", "Guard")]
public sealed class CharacteristicSetGuardTests
{
    private static readonly CharacteristicSet[] Each = Enum.GetValues<CharacteristicSet>()
        .Where(c => c is not (CharacteristicSet.None or CharacteristicSet.All)).ToArray();

    private const CharacteristicSet PowerAndToughness = CharacteristicSet.Power | CharacteristicSet.Toughness;

    private const CharacteristicSet TypeLine =
        CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes;

    [Fact]
    public void TheSetNamesEveryCharacteristic()
    {
        Each.Select(c => c.ToString()).Should().BeEquivalentTo(
            typeof(ObjectCharacteristics).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod is not null).Select(p => p.Name));
        Each.Aggregate(CharacteristicSet.None, (all, c) => all | c).Should().Be(CharacteristicSet.All);
    }

    // ---- what a part changes ----

    public static TheoryData<string, LayerPart, int> Parts()
    {
        var other = Creature("Other", 7, 9, CardSubtype.Wall) with
        {
            ManaCost = "{5}", Colors = [ManaColor.Blue], Types = [CardType.Artifact], Supertypes = [CardSupertype.Legendary],
            Abilities = [AbilityInstance.Printed(Keyword("Defender"))],
        };
        return new TheoryData<string, LayerPart, int>
        {
            { "copy", new LayerPart.Copy(CopySpec.Of(other)), (int)(CharacteristicSet.All & ~CharacteristicSet.Controller) },
            { "rule", new LayerPart.Rule(new RuleChange.CantBlock()), (int)CharacteristicSet.None },
            { "control: you", new LayerPart.Control(PlayerSelector.You), (int)(CharacteristicSet.Controller) },
            { "control: a player", new LayerPart.Control(PlayerSelector.Player(new LayerBoard().Alice)), (int)(CharacteristicSet.Controller) },
            { "type: add", new LayerPart.Type(TypeChange.Add([CardType.Artifact], [CardSubtype.Elf], [CardSupertype.Legendary])), (int)(TypeLine) },
            { "type: remove", new LayerPart.Type(TypeChange.Remove([CardType.Land], [CardSubtype.Dryad], [CardSupertype.Snow])), (int)(TypeLine) },
            { "type: add a subtype", new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Elf])), (int)(CharacteristicSet.Subtypes) },
            { "type: remove a card type", new LayerPart.Type(TypeChange.Remove(types: [CardType.Land])), (int)(CharacteristicSet.Types) },
            { "type: add a supertype", new LayerPart.Type(TypeChange.Add(supertypes: [CardSupertype.Legendary])), (int)(CharacteristicSet.Supertypes) },
            { "type: set a creature form", new LayerPart.Type(TypeChange.SetCreatureForm(CardSubtype.Elk)), (int)(CharacteristicSet.Types | CharacteristicSet.Subtypes) },
            { "type: set land types", new LayerPart.Type(TypeChange.SetLandTypes(CardSubtype.Mountain)), (int)(CharacteristicSet.Subtypes | CharacteristicSet.Abilities) },
            { "type: the exiled card's creature types",
                new LayerPart.Type(TypeChange.CreatureTypesOfLastExiled(Creatures, CardSubtype.Shapeshifter)), (int)(CharacteristicSet.Subtypes) },
            { "colour: set", new LayerPart.Color(ColorChange.Set(ManaColor.Red)), (int)(CharacteristicSet.Colors) },
            { "colour: add", new LayerPart.Color(ColorChange.Add(ManaColor.Red)), (int)(CharacteristicSet.Colors) },
            { "abilities: add", new LayerPart.Abilities(AbilityChange.Add(Keyword("Flying"))), (int)(CharacteristicSet.Abilities) },
            { "abilities: remove all", LosesAllAbilities, (int)(CharacteristicSet.Abilities) },
            { "abilities: remove keyword", new LayerPart.Abilities(AbilityChange.RemoveKeyword("Reach")), (int)(CharacteristicSet.Abilities) },
            { "7a", new LayerPart.PtCda(PtFormula.Of(5, 5)), (int)(PowerAndToughness) },
            { "7b", BaseIs(0, 1), (int)(PowerAndToughness) },
            { "7c", Gets(1, 1), (int)(PowerAndToughness) },
            { "7d", new LayerPart.PtSwitch(), (int)(PowerAndToughness) },
        };
    }

    /// <summary>A creature land with something in every characteristic for a part to change.</summary>
    private static ObjectCharacteristics Probe => Creature("Probe", 1, 2, CardSubtype.Dryad, CardSubtype.Forest) with
    {
        ManaCost = "{1}{G}", Colors = [ManaColor.Green], Types = [CardType.Creature, CardType.Land],
        Supertypes = [CardSupertype.Snow], Abilities = [AbilityInstance.Printed(Keyword("Reach"))],
    };

    [Theory]
    [MemberData(nameof(Parts))]
    public void APartChangesWhatItsLayerLetsIt_AndNothingElse(string name, LayerPart part, int set)
    {
        var expected = (CharacteristicSet)set;
        var b = new LayerBoard();
        var source = b.Add(b.Alice, Permanent("Source", CardType.Enchantment));
        var probe = b.Add(b.Bob, Probe);
        var exiled = b.Add(b.Bob, Creature("Exiled", 3, 3, CardSubtype.Elf));
        b.Change(source, obj => obj with { ExiledWithIt = [exiled] });
        var board = b.State;
        var rows = board.Objects.Select(o => o.Printed).ToArray();
        var before = rows[board.IndexOf(probe)];
        var scope = new EffectScope(new CharacteristicsView(board, rows), source, b.Alice);

        var after = part.Apply(before, new PartContext(scope, board.Find(probe)!, new Timestamp(9)));

        Each.Where(c => !Same(before, after, c)).Aggregate(CharacteristicSet.None, (all, c) => all | c)
            .Should().Be(expected, name);
        part.Changes.Should().Be(expected, name);
        // CR 607.2a: the one change without a formula that reads another object, the card the source exiled.
        part.Reads.Should().Be(ReadsAnExiledCard(part) ? CharacteristicSet.Types | CharacteristicSet.Subtypes : CharacteristicSet.None,
            "a part with no formula is the same whatever the board");
    }

    /// <summary>
    /// What a part reads from the rows of the view other than the one it changes is held to its
    /// <see cref="LayerPart.Reads"/> by behaviour, not by its word: the part is applied to the
    /// source while every characteristic of another permanent is changed in turn. A part that
    /// read a row and said None would let the engine skip a trial that finds a dependency
    /// (CR 613.8a). A kind that does not say reads everything.
    /// </summary>
    [Theory]
    [MemberData(nameof(Parts))]
    public void APartReadsNoRowItDoesNotSay(string name, LayerPart part, int changes)
    {
        _ = changes;
        var found = Read(scope =>
        {
            var source = scope.View.Board.Find(scope.Source)!;
            var after = part.Apply(scope.View[scope.Source], new PartContext(scope, source, new Timestamp(9)));
            return string.Join("|", after.Name, after.ManaCost, string.Join(",", after.Colors.Order()),
                string.Join(",", after.Types.Order()), string.Join(",", after.Subtypes.Order()),
                string.Join(",", after.Supertypes.Order()), string.Join(",", after.Abilities.Select(a => a.Def.ToString())),
                after.Power, after.Toughness, after.Controller);
        }, probeIsExiled: ReadsAnExiledCard(part));
        (found & ~part.Reads).Should().Be(CharacteristicSet.None, name);
    }

    private static bool ReadsAnExiledCard(LayerPart part) =>
        part is LayerPart.Type { Change: TypeChange.LastExiledCreatureTypes };

    [Fact]
    public void APartOfAKindThatDoesNotSayReadsEverything() =>
        typeof(LayerPart).GetProperty("Reads", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(new LayerPart.Text(TextChange.Custom(static (row, _) => row)))
            .Should().Be(CharacteristicSet.All);

    [Fact]
    public void APartThatCountsReadsWhatItsFormulaReads()
    {
        var elves = Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardSubtype.Elf)));
        var formula = new PtFormula(elves, Quantity.CardTypesAmong(Selector.CardsIn(ZoneType.Graveyard)));
        const CharacteristicSet reads = CharacteristicSet.Subtypes | CharacteristicSet.Types;

        formula.Reads.Should().Be(reads);
        new LayerPart.PtCda(formula).Reads.Should().Be(reads);
        new LayerPart.PtSet(formula).Reads.Should().Be(reads);
        new LayerPart.PtModify(formula).Reads.Should().Be(reads);
        new PtFormula(null, 3).Reads.Should().Be(CharacteristicSet.None);
    }

    /// <summary>A function and a legacy class may change anything; a function may read anything,
    /// and a legacy class reads the live game, never the view.</summary>
    [Fact]
    public void TheEscapeHatchesSayEverything()
    {
        var text = new LayerPart.Text(TextChange.Custom(static (row, _) => row));
        text.Changes.Should().Be(CharacteristicSet.All);
        text.Reads.Should().Be(CharacteristicSet.All);

        var legacy = new LayerPart.Opaque(Sublayer.Type, "SomeLegacyEffect", static (row, _) => row);
        legacy.Changes.Should().Be(CharacteristicSet.All);
        legacy.Reads.Should().Be(CharacteristicSet.None);

        ((ViewSelector)Selector.CustomInView(static _ => [])).Reads.Should().Be(CharacteristicSet.All);
        Quantity.Custom(static (_, _) => 0).Reads.Should().Be(CharacteristicSet.All);
    }

    [Fact]
    public void EveryKindOfPartAndChangeHasACase()
    {
        var parts = Parts().Select(row => (LayerPart)row[1]).ToList();
        parts.Select(p => p.GetType())
            .Concat([typeof(LayerPart.Text), typeof(LayerPart.Opaque)])
            .Should().Contain(Kinds(typeof(LayerPart)), "a new part type says what it changes, with a case here");

        var changes = parts.Select(p => p switch
        {
            LayerPart.Type type => type.Change.GetType(),
            LayerPart.Color color => color.Change.GetType(),
            LayerPart.Abilities abilities => abilities.Change.GetType(),
            _ => null,
        }).Where(t => t is not null);
        changes.Should().Contain(
            Kinds(typeof(TypeChange)).Concat(Kinds(typeof(ColorChange))).Concat(Kinds(typeof(AbilityChange))),
            "a new kind of change has a case here");
        Kinds(typeof(TextChange)).Should().ContainSingle("the one kind of text change is the function; a data kind needs a case");
    }

    // ---- what a filter, a selector and a quantity read ----

    private static readonly ObjectFilter Creatures = ObjectFilter.Is(CardType.Creature);

    public static TheoryData<string, ObjectFilter, int> Filters() => new()
    {
        { "any", ObjectFilter.Any, (int)(CharacteristicSet.None) },
        { "a card exiled with it", new ObjectFilter.ExiledWithIt(Creatures), (int)(CharacteristicSet.Types) },
        { "card type", Creatures, (int)(CharacteristicSet.Types) },
        { "chosen creature type", ObjectFilter.OfChosenCreatureType, (int)CharacteristicSet.Subtypes },
        { "chosen colour", ObjectFilter.OfChosenColor, (int)CharacteristicSet.Colors },
        { "subtype", ObjectFilter.Is(CardSubtype.Elf), (int)(CharacteristicSet.Subtypes) },
        { "supertype", ObjectFilter.Is(CardSupertype.Legendary), (int)(CharacteristicSet.Supertypes) },
        { "historic", ObjectFilter.Historic, (int)TypeLine },
        { "permanent card", ObjectFilter.PermanentCard, (int)CharacteristicSet.Types },
        { "card types in your graveyard", new ConditionDef.GraveyardCount(
            Quantity.CardTypesAmong(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou)),
            ConditionDef.CountComparison.AtLeast, 2).AsFilter(), (int)CharacteristicSet.Types },
        { "colour", ObjectFilter.Is(ManaColor.Red), (int)(CharacteristicSet.Colors) },
        { "keyword", ObjectFilter.HasKeyword("Flying"), (int)(CharacteristicSet.Abilities) },
        { "permanent mana value at least", ObjectFilter.PermanentManaValueAtLeast(1), (int)CharacteristicSet.ManaCost },
        { "card mana value at most", ObjectFilter.CardManaValueAtMost(1), (int)CharacteristicSet.ManaCost },
        { "multicolored", ObjectFilter.Multicolored, (int)CharacteristicSet.Colors },
        { "you control", ObjectFilter.YouControl, (int)(CharacteristicSet.Controller) },
        { "read for another player", ObjectFilter.For(new LayerBoard().Bob, ObjectFilter.YouControl & Creatures),
            (int)(CharacteristicSet.Controller | CharacteristicSet.Types) },
        { "with counters", ObjectFilter.HasCounters(), (int)(CharacteristicSet.None) },
        { "you don't control", ObjectFilter.OpponentControls, (int)(CharacteristicSet.Controller) },
        { "an opponent controls", ObjectFilter.AnOpponentControls, (int)(CharacteristicSet.Controller) },
        { "other", ObjectFilter.Other, (int)(CharacteristicSet.None) },
        { "and", Creatures & ObjectFilter.YouControl, (int)(CharacteristicSet.Types | CharacteristicSet.Controller) },
        { "or", ObjectFilter.Is(CardSubtype.Elf) | ObjectFilter.Is(ManaColor.Red), (int)(CharacteristicSet.Subtypes | CharacteristicSet.Colors) },
        { "not", !ObjectFilter.HasKeyword("Flying"), (int)(CharacteristicSet.Abilities) },
        { "token", ObjectFilter.Token, (int)(CharacteristicSet.None) },
        { "tapped", ObjectFilter.Tapped, (int)(CharacteristicSet.None) },
        { "monstrous", ObjectFilter.Monstrous, (int)CharacteristicSet.None },
        { "modified", new ObjectFilter.IsModified(), (int)(CharacteristicSet.Subtypes | CharacteristicSet.Controller) },
        { "suspected", ObjectFilter.Suspected, (int)CharacteristicSet.None },
        { "transformed", new ObjectFilter.IsTransformed(), (int)CharacteristicSet.None },
        { "attacking", ObjectFilter.Attacking, (int)(CharacteristicSet.None) },
        { "entered this turn", new ObjectFilter.EnteredThisTurn(), (int)CharacteristicSet.None },
        { "source entered this turn", new ObjectFilter.SourceMatches(new ObjectFilter.EnteredThisTurn()), (int)CharacteristicSet.None },
        { "dash price was paid", new ObjectFilter.PricePaidWas(AlternativePriceKeyword.Dash), (int)CharacteristicSet.None },
        { "attacking alone", new ObjectFilter.IsAttackingAlone(), (int)CharacteristicSet.None },
        { "blocking the source", new ObjectFilter.BlocksSource(), (int)CharacteristicSet.None },
        { "commander", new ObjectFilter.IsCommander(), (int)CharacteristicSet.None },
        { "enchanted", ObjectFilter.Enchanted, (int)CharacteristicSet.Subtypes },
        { "modified", ObjectFilter.Modified, (int)(CharacteristicSet.Subtypes | CharacteristicSet.Controller) },
        { "during your turn", ObjectFilter.DuringYourTurn, (int)(CharacteristicSet.None) },
        { "during turns other than yours", new ObjectFilter.InAnotherTurn(), (int)CharacteristicSet.None },
        { "you own", ObjectFilter.OwnedByYou, (int)(CharacteristicSet.None) },
        { "you have cast no spell this turn", ObjectFilter.YouHaveCastNoSpellThisTurn, (int)(CharacteristicSet.None) },
        { "you have drawn two cards this turn", new ObjectFilter.TurnCountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.CardsDrawn), 2), (int)CharacteristicSet.None },
        { "you have at most one card in hand", new ObjectFilter.PlayerCount(new ConditionDef.PlayerCount(
            ConditionDef.CountSubject.You, ConditionDef.CountMeasure.Hand, ConditionDef.CountComparison.AtMost, 1)), (int)CharacteristicSet.None },
        { "counters on the source", ObjectFilter.SourceHasCounters(CounterType.Level, 2, 4), (int)(CharacteristicSet.None) },
        { "blocking", new ObjectFilter.Blocking(), (int)CharacteristicSet.None },
        { "nonland permanents entered", ObjectFilter.YouHadNonlandEntries(2), (int)CharacteristicSet.None },
        { "blocked", ObjectFilter.Blocked, (int)CharacteristicSet.None },
        { "named", ObjectFilter.Named("Source"), (int)CharacteristicSet.Name },
        { "has the source's name", ObjectFilter.SharesNameWithSource, (int)CharacteristicSet.Name },
        { "has something attached", ObjectFilter.HasAttached(Creatures), (int)CharacteristicSet.Types },
        { "attached to a creature", new ObjectFilter.AttachedToMatching(Creatures), (int)CharacteristicSet.Types },
        { "its controller has at least 20 life", new ObjectFilter.ReadAsController(LifeAtLeast20), (int)CharacteristicSet.Controller },
        { "exact power and toughness", new ObjectFilter.ExactPt(2, 2), (int)(CharacteristicSet.Types | PowerAndToughness) },
        { "base power and toughness", new ObjectFilter.BaseSize(2, 2), (int)(CharacteristicSet.Types | PowerAndToughness) },
        { "power equals toughness", new ObjectFilter.PowerEqualsToughness(), (int)(CharacteristicSet.Types | PowerAndToughness) },
        { "power at least", ObjectFilter.PowerAtLeast(3), (int)(CharacteristicSet.Power | CharacteristicSet.Types) },
        { "power at most", ObjectFilter.PowerAtMost(2), (int)(CharacteristicSet.Power | CharacteristicSet.Types) },
        { "toughness at least", ObjectFilter.ToughnessAtLeast(3), (int)(CharacteristicSet.Toughness | CharacteristicSet.Types) },
        { "toughness at most", ObjectFilter.ToughnessAtMost(2), (int)(CharacteristicSet.Toughness | CharacteristicSet.Types) },
        { "power less than the source", ObjectFilter.PowerLessThanSource, (int)(CharacteristicSet.Power | CharacteristicSet.Types) },
        { "power greater than the source", ObjectFilter.PowerGreaterThanSource, (int)(CharacteristicSet.Power | CharacteristicSet.Types) },
        { "the attached host", ObjectFilter.AttachedHost, (int)(CharacteristicSet.None) },
        { "shares a creature type with the host", ObjectFilter.SharesCreatureTypeWithAttachedHost, (int)(CharacteristicSet.Subtypes) },
        { "you control one", ObjectFilter.YouControlA(Creatures), (int)(CharacteristicSet.Types | CharacteristicSet.Controller) },
        { "you control at least", ObjectFilter.YouControlAtLeast(1, Creatures), (int)(CharacteristicSet.Types | CharacteristicSet.Controller) },
        { "you control total power", ObjectFilter.YouControlTotalPower(3), (int)(CharacteristicSet.Types | CharacteristicSet.Power | CharacteristicSet.Controller) },
        { "you have max speed", ObjectFilter.YouHaveMaxSpeed, (int)(CharacteristicSet.None) },
        { "you are poisoned", ObjectFilter.YouArePoisoned, (int)(CharacteristicSet.None) },
        { "you are the monarch", ObjectFilter.YouAreTheMonarch, (int)(CharacteristicSet.None) },
        { "you have completed a dungeon", ObjectFilter.YouHaveCompletedDungeon, (int)CharacteristicSet.None },
        { "you have the initiative", ObjectFilter.YouHaveTheInitiative, (int)CharacteristicSet.None },
        { "you have the city's blessing", ObjectFilter.YouHaveTheCitysBlessing, (int)(CharacteristicSet.None) },
        { "one on the battlefield", ObjectFilter.OnTheBattlefield(Creatures), (int)(CharacteristicSet.Types) },
        { "battlefield count", new ObjectFilter.DeclarationBattlefieldCount(Creatures, 1), (int)CharacteristicSet.Types },
        { "attached to the source", ObjectFilter.AttachedToSource, (int)(CharacteristicSet.None) },
        { "the source is attached", ObjectFilter.SourceAttached, (int)(CharacteristicSet.None) },
        { "unspent green below a threshold", ObjectFilter.UnspentBelow(ManaColor.Green, 2), (int)CharacteristicSet.None },
        { "your devotion is below", ObjectFilter.YourDevotionBelow(1, ManaColor.White), (int)(CharacteristicSet.ManaCost | CharacteristicSet.Controller) },
    };

    private static ObjectFilter LifeAtLeast20 => new ConditionDef.PlayerCount(ConditionDef.CountSubject.You,
        ConditionDef.CountMeasure.Life, ConditionDef.CountComparison.AtLeast, 20).AsFilter();

    [Theory]
    [MemberData(nameof(Filters))]
    public void AFilterReadsWhatItSays_AndNothingElse(string name, ObjectFilter filter, int set)
    {
        var expected = (CharacteristicSet)set;
        filter.Reads.Should().Be(expected, name);
        var selector = (ViewSelector)Selector.Permanents(filter);
        selector.Reads.Should().Be(expected, "a selector over a zone reads what its filter reads");
        string Select(EffectScope scope) => string.Join(",", selector.Select(scope));
        var observed = filter is ObjectFilter.LowerPowerThanSource or ObjectFilter.HigherPowerThanSource
            ? Read(Select, probePower: 2, sourcePower: 3) | Read(Select, probePower: 3, sourcePower: 3) | Read(Select, probePower: 4, sourcePower: 3)
            : filter is ObjectFilter.IsHistoricObject ? Read(Select, probeSubtype: CardSubtype.Saga, probeType: CardType.Artifact)
            : filter == ObjectFilter.PermanentCard ? Read(Select, probeType: CardType.Artifact)
            : filter is ObjectFilter.GraveyardQuantity ? Read(Select, probeInGraveyard: true)
            : Read(Select, probeIsAttachment: filter is ObjectFilter.WithAttached or ObjectFilter.IsModified,
                probeIsExiled: filter is ObjectFilter.ExiledWithIt, bobLife: filter is ObjectFilter.ReadAsController ? 19 : 20,
                probeBaseSize: filter is ObjectFilter.BaseSize);
        // At strength 2, changing only the type cannot reveal a threshold of 3.
        // Test the boundary too, so a noncreature with a retained P/T row is distinguishable.
        if (filter is ObjectFilter.PowerCompared power) observed |= Read(Select, power.Value);
        if (filter is ObjectFilter.ToughnessCompared toughness) observed |= Read(Select, probeToughness: toughness.Value);
        // A second colour is what "multicolored" asks for: one colour changed on a colourless object cannot reveal it.
        if (filter is ObjectFilter.ColorsCounted) observed |= Read(Select, probeColor: ManaColor.Green);
        // The same for the sum: it is 2 at the first strength (the power changes the answer), and the threshold itself reveals the type and the controller.
        if (filter is ObjectFilter.YouControlTotalPowerAtLeast total) observed |= Read(Select, total.AtLeast);
        observed.Should().Be(expected, name);
    }

    [Fact]
    public void EveryKindOfFilterHasACase()
    {
        var seen = new HashSet<Type>();
        foreach (var row in Filters()) Walk((ObjectFilter)row[1]);
        seen.Should().Contain(Kinds(typeof(ObjectFilter)).Where(type => !type.IsAssignableTo(typeof(ObjectFilter.LiveOnly))), "a new kind of filter says what it reads, with a case here");

        void Walk(ObjectFilter filter)
        {
            seen.Add(filter.GetType());
            foreach (var inner in filter.GetType().GetProperties().Where(p => p.PropertyType == typeof(ObjectFilter)))
                Walk((ObjectFilter)inner.GetValue(filter)!);
        }
    }

    public static TheoryData<string, Selector, int> Selectors() => new()
    {
        { "the source", Selector.Source, (int)(CharacteristicSet.None) },
        { "what it is attached to", Selector.AttachedTo, (int)(CharacteristicSet.None) },
        { "what it is attached to, while a creature", Selector.AttachedToMatching(Creatures), (int)(CharacteristicSet.Types) },
        { "a zone", Selector.CardsIn(ZoneType.Battlefield, Creatures), (int)(CharacteristicSet.Types) },
        { "a zone, any card", Selector.CardsIn(ZoneType.Battlefield), (int)(CharacteristicSet.None) },
    };

    [Theory]
    [MemberData(nameof(Selectors))]
    public void ASelectorReadsWhatItSays_AndNothingElse(string name, Selector selector, int set)
    {
        var expected = (CharacteristicSet)set;
        ((ViewSelector)selector).Reads.Should().Be(expected, name);
        Read(scope => string.Join(",", selector.Select(scope))).Should().Be(expected, name);
    }

    /// <summary>The probe is not the source, so the filtered source is held to its set apart.</summary>
    [Fact]
    public void AFilteredSourceReadsWhatItsFilterReads() =>
        ((ViewSelector)Selector.SourceMatching(Creatures)).Reads.Should().Be(CharacteristicSet.Types);

    public static TheoryData<string, Quantity, int> Quantities()
    {
        var creatures = Quantity.Count(Selector.Permanents(Creatures));
        return new TheoryData<string, Quantity, int>
        {
            { "a number", Quantity.Of(3), (int)(CharacteristicSet.None) },
            { "a count", creatures, (int)(CharacteristicSet.Types) },
            { "greatest power", Quantity.GreatestPower(Selector.Permanents(ObjectFilter.YouControl)),
                (int)(CharacteristicSet.Types | CharacteristicSet.Controller | CharacteristicSet.Power) },
            { "greatest mana value", Quantity.GreatestManaValue(Selector.Permanents(Creatures & ObjectFilter.YouControl)),
                (int)(CharacteristicSet.Types | CharacteristicSet.Controller | CharacteristicSet.ManaCost) },
            { "total mana value", Quantity.TotalManaValue(Selector.Permanents(Creatures & ObjectFilter.YouControl)),
                (int)(CharacteristicSet.Types | CharacteristicSet.Controller | CharacteristicSet.ManaCost) },
            { "card types among", Quantity.CardTypesAmong(Selector.Permanents(ObjectFilter.Is(CardSubtype.Elf))), (int)(CharacteristicSet.Subtypes | CharacteristicSet.Types) },
            { "distinct mana values in graveyard", Quantity.ManaValuesAmong(Selector.CardsIn(ZoneType.Graveyard)),
                (int)CharacteristicSet.ManaCost },
            { "distinct names", Quantity.DistinctNamesAmong(Selector.Permanents()), (int)CharacteristicSet.Name },
            { "distinct colors", Quantity.ColorsAmong(Selector.Permanents()), (int)CharacteristicSet.Colors },
            { "basic land types", Quantity.BasicLandTypesAmong(Selector.Permanents(Creatures)),
                (int)(CharacteristicSet.Types | CharacteristicSet.Subtypes) },
            { "twice a count", creatures * 2, (int)(CharacteristicSet.Types) },
            { "your unspent green", Quantity.Unspent(ManaColor.Green), (int)CharacteristicSet.None },
            { "your life", Quantity.YourLife, (int)(CharacteristicSet.None) },
            { "your party", Quantity.YourParty, (int)(CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Controller) },
            { "a nonnegative count", Quantity.Nonnegative(creatures), (int)CharacteristicSet.Types },
            { "your greatest commander mana value", Quantity.YourGreatestCommanderManaValue, (int)CharacteristicSet.ManaCost },
            { "counters on the source", Quantity.CountersOnSource(CounterType.Charge), (int)(CharacteristicSet.None) },
            { "by counters on the source", Quantity.ByCountersOnSource(CounterType.Level, [(0, 1, 2)]), (int)(CharacteristicSet.None) },
            { "a sum", creatures + Quantity.Count(Selector.Permanents(ObjectFilter.Is(ManaColor.Red))), (int)(CharacteristicSet.Types | CharacteristicSet.Colors) },
            { "a difference", Quantity.YourLife - creatures, (int)(CharacteristicSet.Types) },
            { "the exiled card's power", new Quantity.OfLastExiled(Creatures, false), (int)(CharacteristicSet.Types | CharacteristicSet.Power) },
            { "the exiled card's toughness", new Quantity.OfLastExiled(Creatures, true), (int)(CharacteristicSet.Types | CharacteristicSet.Toughness) },
            { "negated", -Quantity.Count(Selector.Permanents(ObjectFilter.YouControl)), (int)(CharacteristicSet.Controller) },
        };
    }

    [Theory]
    [MemberData(nameof(Quantities))]
    public void AQuantityReadsWhatItSays_AndNothingElse(string name, Quantity quantity, int set)
    {
        var expected = (CharacteristicSet)set;
        quantity.Reads.Should().Be(expected, name);
        Read(scope => quantity.Evaluate(scope, scope.Source).ToString(),
            probeIsCommander: quantity is Quantity.GreatestCommanderManaValueOfYou,
            // CR 305.6. A count of basic land types sees only a basic land type come and go.
            probeSubtype: quantity switch
            {
                Quantity.BasicLandTypesOf => CardSubtype.Forest,
                Quantity.PartyOfYou => CardSubtype.Cleric,
                _ => null,
            },
            probeIsExiled: quantity is Quantity.OfLastExiled,
            probeInGraveyard: quantity is Quantity.ManaValuesOf,
            secondGraveyardCard: quantity is Quantity.ManaValuesOf).Should().Be(expected, name);
    }

    /// <summary>The two kinds the legacy adapter makes ask the live game and read no row of the
    /// view; they go with the adapter (step 6.15). Everything else has a case above.</summary>
    [Fact]
    public void EveryKindOfSelectorAndQuantityHasACase()
    {
        var core = typeof(LayerEngine).Assembly.GetTypes();

        var selectors = Selectors().Select(row => row[1].GetType()).Append(Selector.CustomInView(static _ => []).GetType());
        core.Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(ViewSelector)) && t.Name != "AffectedByLegacyEffect")
            .Should().BeSubsetOf(selectors, "a new kind of selector says what it reads, with a case here");

        var seen = new HashSet<Type> { Quantity.Custom(static (_, _) => 0).GetType() };
        foreach (var row in Quantities()) Walk((Quantity)row[1]);
        core.Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Quantity)) && t.Name != "LegacyQuantity")
            .Should().BeSubsetOf(seen, "a new kind of quantity says what it reads, with a case here");

        void Walk(Quantity quantity)
        {
            seen.Add(quantity.GetType());
            foreach (var inner in quantity.GetType().GetProperties().Where(p => p.PropertyType == typeof(Quantity)))
                Walk((Quantity)inner.GetValue(quantity)!);
        }
    }

    /// <summary>
    /// The characteristics <paramref name="read"/> turns out to depend on: over a
    /// permanent in every combination of being red, a creature, an Elf,
    /// legendary, flying, yours and costing white mana, each characteristic is changed alone and the
    /// answer compared. The source is an Aura on that permanent.
    /// </summary>
    private static CharacteristicSet Read(Func<EffectScope, string> read, int probePower = 2,
        bool probeIsAttachment = false, int? sourcePower = null, bool probeIsCommander = false,
        int probeToughness = 2, ManaColor? probeColor = null, CardSubtype? probeSubtype = null, bool probeIsExiled = false,
        CardType probeType = CardType.Creature, bool probeInGraveyard = false, bool secondGraveyardCard = false,
        int bobLife = 20, bool probeBaseSize = false)
    {
        var b = new LayerBoard();
        var source = b.Add(b.Alice, sourcePower is { } power
            ? Creature("Source", power, 2) : Permanent("Source", CardType.Enchantment));
        var probe = b.Add(b.Alice, Permanent("Source", CardType.Artifact),
            probeInGraveyard ? ZoneType.Graveyard : ZoneType.Battlefield);
        if (secondGraveyardCard) b.Add(b.Alice, Permanent("Other", CardType.Artifact), ZoneType.Graveyard);
        if (probeIsCommander) b.Change(probe, obj => obj with { Commander = true });
        if (probeIsAttachment) b.Attach(probe, source);
        else b.Attach(source, probe);
        b.Change(source, obj => obj with { ChosenCreatureType = CardSubtype.Elf, ChosenColor = ManaColor.Red });
        if (probeIsExiled) b.Change(source, obj => obj with { ExiledWithIt = [probe] });
        b.SetLife(b.Alice, 20);
        b.SetLife(b.Bob, bobLife);
        var board = b.State;
        var at = board.IndexOf(probe);
        var printed = board.Objects.Select(o => o.Printed).ToArray();

        var found = CharacteristicSet.None;
        for (var combination = 0; combination < 1 << 7; combination++)
        {
            var row = printed[at] with { Power = probePower, Toughness = probeToughness, Controller = b.Bob };
            if (probeColor is { } color) row = row with { Colors = row.Colors.Add(color) };
            var toggles = new[]
            {
                CharacteristicSet.Colors, CharacteristicSet.Types, CharacteristicSet.Subtypes,
                CharacteristicSet.Supertypes, CharacteristicSet.Abilities, CharacteristicSet.Controller, CharacteristicSet.ManaCost,
            };
            for (var t = 0; t < toggles.Length; t++)
                if ((combination & (1 << t)) != 0) row = Changed(row, toggles[t], b, probeIsAttachment, probeSubtype, probeType);

            var now = Answer(row);
            foreach (var characteristic in Each)
                if (Answer(Changed(row, characteristic, b, probeIsAttachment, probeSubtype, probeType)) != now) found |= characteristic;
        }
        return found;

        string Answer(ObjectCharacteristics row)
        {
            var rows = (ObjectCharacteristics[])printed.Clone();
            rows[at] = row;
            var view = probeBaseSize
                ? new CharacteristicsView.WithBaseSizes(board, rows, rows.Select(c => (c.Power, c.Toughness)).ToArray())
                : new CharacteristicsView(board, rows);
            return read(new EffectScope(view, source, b.Alice));
        }
    }

    /// <summary><paramref name="row"/> with one characteristic changed and the others as they were.</summary>
    private static ObjectCharacteristics Changed(
        ObjectCharacteristics row, CharacteristicSet characteristic, LayerBoard b, bool probeIsAttachment,
        CardSubtype? probeSubtype = null, CardType probeType = CardType.Creature) =>
        characteristic switch
        {
            CharacteristicSet.Name => row with { Name = row.Name + "!" },
            CharacteristicSet.ManaCost => row with { ManaCost = row.ManaCost + "{W}" },
            CharacteristicSet.Colors => row with { Colors = Toggled(row.Colors, ManaColor.Red) },
            CharacteristicSet.Types => row with { Types = Toggled(row.Types, probeType) },
            CharacteristicSet.Subtypes => row with { Subtypes = Toggled(row.Subtypes, probeSubtype ?? (probeIsAttachment ? CardSubtype.Aura : CardSubtype.Elf)) },
            CharacteristicSet.Supertypes => row with { Supertypes = Toggled(row.Supertypes, CardSupertype.Legendary) },
            CharacteristicSet.Abilities => row with
            {
                Abilities = row.HasKeyword("Flying") ? [] : [AbilityInstance.Printed(Keyword("Flying"))],
            },
            CharacteristicSet.Power => row with { Power = (row.Power ?? 0) + 1 },
            CharacteristicSet.Toughness => row with { Toughness = (row.Toughness ?? 0) + 1 },
            CharacteristicSet.Controller => row with { Controller = row.Controller == b.Alice ? b.Bob : b.Alice },
            _ => throw new ArgumentOutOfRangeException(nameof(characteristic), characteristic, "one characteristic"),
        };

    private static System.Collections.Immutable.ImmutableHashSet<T> Toggled<T>(
        System.Collections.Immutable.ImmutableHashSet<T> set, T item) =>
        set.Contains(item) ? set.Remove(item) : set.Add(item);

    private static bool Same(ObjectCharacteristics a, ObjectCharacteristics b, CharacteristicSet characteristic) =>
        characteristic switch
        {
            CharacteristicSet.Name => a.Name == b.Name,
            CharacteristicSet.ManaCost => a.ManaCost == b.ManaCost,
            CharacteristicSet.Colors => a.Colors.SetEquals(b.Colors),
            CharacteristicSet.Types => a.Types.SetEquals(b.Types),
            CharacteristicSet.Subtypes => a.Subtypes.SetEquals(b.Subtypes),
            CharacteristicSet.Supertypes => a.Supertypes.SetEquals(b.Supertypes),
            CharacteristicSet.Abilities =>
                (ObjectCharacteristics.Blank with { Abilities = a.Abilities }).SameAs(ObjectCharacteristics.Blank with { Abilities = b.Abilities }),
            CharacteristicSet.Power => a.Power == b.Power,
            CharacteristicSet.Toughness => a.Toughness == b.Toughness,
            CharacteristicSet.Controller => a.Controller == b.Controller,
            _ => throw new ArgumentOutOfRangeException(nameof(characteristic), characteristic, "one characteristic"),
        };

    private static IEnumerable<Type> Kinds(Type closedSet) =>
        closedSet.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(t => t.IsSubclassOf(closedSet));
}
