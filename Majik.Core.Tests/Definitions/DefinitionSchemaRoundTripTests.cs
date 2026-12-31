using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Tests.Definitions.Cases;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Definitions;

/// <summary>Rebuilds the record cases and installed declarations through the definition text.</summary>
[Trait("Category", "Guard")]
public sealed class DefinitionSchemaRoundTripTests(ITestOutputHelper output)
{
    private static DefinitionSchema Schema => DefinitionSchema.Shared;

    [Fact]
    public void EachRecordCaseRoundTrips()
    {
        var count = 0;
        var errors = new List<string>();
        foreach (var (type, example) in DefinitionCases.All)
        {
            try
            {
                var original = example.Example();
                var copy = Check(type, original);
                if (example.OneInstance)
                    Assert.Same(original, copy);

                foreach (var different in example.Different())
                    Assert.NotEqual(copy, Check(type, different));
                count++;
            }
            catch (Exception error)
            {
                errors.Add($"{type.FullName}: {error.Message}");
            }
        }
        output.WriteLine($"Round-tripped {count} record cases.");
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void EachRefusedConstructionReportsAPathInText()
    {
        var errors = new List<string>();
        var count = 0;
        foreach (var (type, example) in DefinitionCases.All)
        {
            foreach (var refusal in example.Refused())
            {
                count++;
                var direct = Record.Exception(() => refusal.Direct());
                var throughText = Record.Exception(() => refusal.ThroughText(type));
                if (direct is not ArgumentException || throughText is not FormatException actual
                    || !actual.Message.Contains($"{type.Name}: ", StringComparison.Ordinal)
                    || !actual.Message.Contains(", byte ", StringComparison.Ordinal))
                    errors.Add($"{type.FullName}: expected a refusal in C# and a text path; got {direct?.Message} / {throughText?.Message ?? "no text exception"}.");
            }
        }
        output.WriteLine($"Checked {count} refused constructions.");
        Assert.True(count > 0 && errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void EveryInstalledDeclarationRoundTrips()
    {
        var count = 0;
        var failures = new List<string>();
        foreach (var (name, key, declaration) in GeneratedCardInventory.Entries
                     .Select(entry => (entry.Name, entry.ClassKey, entry.Declaration))
                     .Concat(GeneratedCardInventory.RegisteredNames().Distinct(StringComparer.Ordinal)
                         .Where(name => !GeneratedCardInventory.Contains(name))
                         .Select(name => (name, "Handwritten", NamedCardFactory.DeclaredDefinitionOf(name)!))
                         .Where(row => row.Item3 is not null)))
        {
            try
            {
                var text = DefinitionText.Write(key, declaration);
                var copy = DefinitionText.Read(text, key, name);
                SameValueAndParts(declaration, copy);
                Assert.True(text.AsSpan().SequenceEqual(DefinitionText.Write(key, copy)), "The rewritten text changed.");
            }
            catch (Exception error) { failures.Add($"{name}: {error.Message}"); }
            count++;
        }
        output.WriteLine($"Round-tripped {count} installed declarations.");
        Assert.True(count > 0, "The catalog must contain declarations.");
        Assert.True(failures.Count == 0, $"{failures.Count} failed.{Environment.NewLine}{string.Join(Environment.NewLine, failures.Take(30))}");
    }

    [Fact]
    public void SupportingValuesPreserveSymbolsAndCollectionState()
    {
        var cost = ManaCost.Parse("{X}{2}{C}{W/U}{2/W}{G/W/P}{W}");
        Check(cost.GetType(), cost);
        var defender = PlayerRef.DefendingPlayer;
        Check(defender.GetType(), defender);
        Assert.Throws<InvalidOperationException>(() => Schema.CheckValue(typeof(Guid),
            new Guid("00000000-0000-0000-0000-000000000001")));

        var creatureType = Schema.Get(typeof(AsEntersChoiceDef));
        Assert.Equal(new AsEntersChoiceDef(), creatureType.Construct(new Dictionary<string, object?>
        {
            [nameof(AsEntersChoiceDef.Slot)] = ChoiceSlot.CreatureType,
        }));

        var array = typeof(ImmutableArray<(int Min, int Max, int Value)>);
        var absent = DefinitionText.ReadValue(DefinitionText.WriteValue(array, DefinitionValues.Collect(array, null)), array);
        var empty = DefinitionText.ReadValue(DefinitionText.WriteValue(array, DefinitionValues.Collect(array, [])), array);
        Assert.Null(DefinitionValues.Items(array, absent!));
        Assert.Empty(DefinitionValues.Items(array, empty!)!);
    }

    [Fact]
    public void SupportingShapesCompareCollectionsByValue()
    {
        object[] examples =
        [
            TypeChange.SetLandTypes(CardSubtype.Swamp, CardSubtype.Island),
            ColorChange.Add(ManaColor.Red, ManaColor.Blue),
            new ObjectFilter.DevotionBelow(5, [ManaColor.Green, ManaColor.Blue]),
            new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtCda(PtFormula.Of(1, 2))), characteristicDefining: true)
            {
                FunctionsIn = ImmutableHashSet.Create(ZoneType.Graveyard, ZoneType.Exile),
            },
            new Quantity.BandedByCounters(CounterType.PlusOnePlusOne, [(1, 2, 3), (4, 5, 6)]),
            new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.Tapped)]),
        ];
        var errors = examples.Select(example => Record.Exception(() =>
            Assert.Equal(example.GetHashCode(), Check(example.GetType(), example).GetHashCode())))
            .OfType<Exception>().Select(error => error.Message).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void SupportingShapesOutsideTheCompiledAndCaseWitnessesRoundTrip()
    {
        var spent = new Quantity.UnspentMana(ManaColor.Red);
        object[] examples =
        [
            new ObjectCostGroup(Names: CostNames.Different, MinimumTotalPower: 4, Range: new(6)),
            new CostAmount.SpellsCast(CostSpellHistory.Creature, Exactly: 0),
            new QuantityDef.TurnCount(QuantityDef.TurnFact.CardsDiscarded),
            new RuleEffects.AttachmentBonus(2, 1, "Flying"),
            new AbilityChange.RemoveKeywordAbility("Flying"),
            new AbilityDef.Activated("{T}: Add {G}."),
            new AbilityDef.Triggered("Whenever this creature attacks, draw a card."),
            new AbilityDef.BasicLandMana(CardSubtype.Forest),
            new AbilityDef.EntryReplacement(2),
            new AbilityDef.Other("Spells you cast cost {1} less to cast."),
            DurationDef.Indefinite,
            DurationDef.UntilEndOfCombat,
            DurationDef.UntilYouLoseControl,
            new LayerPart.Control(PlayerSelector.You),
            PlayerSelector.Player(PlayerRef.DefendingPlayer),
            new LayerPart.PtSwitch(),
            new Quantity.Negated(new Quantity.Constant(2)),
            new Quantity.SourceCounterCount(CounterType.Charge),
            new RuleChange.AdditionalLandPlay(),
            new RuleChange.AssignsByToughness(),
            new RuleChange.AttacksAsThoughNoDefender(),
            new RuleChange.CantActivate(ExcludesManaAbilities: true),
            new RuleChange.CantBeEnchanted(KeepsExisting: false),
            new RuleChange.CantBeSacrificed(),
            new RuleChange.CantCrew(),
            new RuleChange.Lasting(),
            new RuleChange.MustAttackPlayer(PlayerRef.DefendingPlayer),
            new RuleChange.MustBlockEachAttacker(),
            new RuleChange.RetainMana(ManaColor.Green),
            new RuleChange.Saddled(),
            new RuleChange.SearchNeedsPayment(),
            new RuleChange.TriggerCount(new TriggerCountCause.BattlefieldMove(TriggerCountObjects.Artifact | TriggerCountObjects.Creature,
                OnlyYourMoves: true, IncludesDeparture: false), TriggerCountSource.PermanentYouControl, TriggerCountChange.AddOne),
            new AnnouncedXSelector(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), new(XMeasuredBy.Power, false, true)),
            Selector.Described("target creature with power less than X"),
            new ObjectFilter.ALibraryIsAtMost(5),
            new ObjectFilter.AnOpponentWasDealtAtLeast(3),
            new ObjectFilter.AnyOnTheBattlefield(ObjectFilter.Is(CardType.Artifact)),
            new ObjectFilter.BlocksSource(),
            new ObjectFilter.ControlsGreatest(CardType.Artifact, GreatestMeasure.ManaValue),
            new ObjectFilter.ControlsMoreThanCombatOpponent(CardType.Land),
            new ObjectFilter.ControlsMostPermanents(CardType.Creature),
            new ObjectFilter.ControlsCreaturesOfOneType(3),
            new ObjectFilter.DeclarationBattlefieldCount(ObjectFilter.Is(CardSubtype.Island), 5),
            new ObjectFilter.ExactPt(2, 3),
            new ObjectFilter.HasChosenCreatureType(),
            new ObjectFilter.HasName("A named permanent"),
            new ObjectFilter.IsAttackingAlone(),
            new ObjectFilter.EnteredThisTurn(SpellsOutBattlefield: true),
            new ObjectFilter.SourceMatches(new ObjectFilter.EnteredThisTurn()),
            new ConditionDef.SourceEnteredThisTurn("this land"),
            new ConditionDef.EntryOrControl(new("this land"), new(ObjectFilter.Is(CardType.Land))),
            new ConditionDef.CountersPutThisWay(CounterType.PlusOnePlusOne, 2),
            ObjectFilter.Historic,
            new ObjectFilter.IsMonstrous(),
            new ObjectFilter.IsSuspected(),
            new ObjectFilter.IsTheAttachedHost(),
            new ObjectFilter.NoSpellCastByYouThisTurn(),
            new ObjectFilter.PlayerCount(new ConditionDef.PlayerCount(ConditionDef.CountSubject.AnOpponent,
                ConditionDef.CountMeasure.Poison, ConditionDef.CountComparison.AtLeast, 3)),
            new ObjectFilter.TurnCountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.CardsDrawn), 2),
            new ObjectFilter.SharesTheSourcesName(),
            new ObjectFilter.SharesTypeWithHost(),
            new ObjectFilter.SourceCounters(CounterType.Charge, 1, 5),
            new ObjectFilter.SourceIsAttached(),
            new ObjectFilter.UnspentManaBelow(spent, 2, new Quantity.UnspentMana(ManaColor.Green)),
            new ObjectFilter.YouAreAtMaxSpeed(),
            new ObjectFilter.YouControlTotalPowerAtLeast(8),
            new ObjectFilter.YouDeclaredAtLeastAttackers(3),
            new ObjectFilter.YouHavePoison(),
        ];
        var errors = examples.Select(example => (example.GetType(), Error: Record.Exception(() => Check(example.GetType(), example))))
            .Where(result => result.Error is not null).Select(result => $"{result.Item1.Name}: {result.Error!.Message}").ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));

        // LayerPart.Text has only a runtime-only TextChange implementation.
        var runtimeText = new LayerPart.Text(TextChange.Custom(static (row, _) => row));
        Assert.Throws<InvalidOperationException>(() => DefinitionText.WriteValue(typeof(LayerPart), runtimeText));
    }

    private static object Check(Type slot, object value)
    {
        var text = DefinitionText.WriteValue(slot, value);
        var copy = DefinitionText.ReadValue(text, slot)!;
        SameValueAndParts(value, copy);
        // The game's reader binds on demand and refuses a slot that no definition has.
        if (DefinitionSchema.ForRead.Contains(slot))
            SameValueAndParts(value, DefinitionText.ReadValue(text, slot, DefinitionSchema.ForRead)!);
        Assert.True(text.AsSpan().SequenceEqual(DefinitionText.WriteValue(slot, copy)), "The rewritten text changed.");
        return copy;
    }

    private static void SameValueAndParts(object value, object copy)
    {
        Assert.Equal(value.GetType(), copy.GetType());
        Assert.True(value.Equals(copy), $"Reconstruction changes the value of {value.GetType().FullName}.");
        SameParts(value, copy);
    }

    private static void SameParts(object? before, object? after)
    {
        if (before is null || after is null)
        {
            Assert.Equal(before, after);
            return;
        }
        var type = before.GetType();
        Assert.Equal(type, after.GetType());
        if (DefinitionValues.IsScalar(type))
        {
            Assert.Equal(before, after);
            return;
        }

        var shape = DefinitionValues.Components(type) is null ? Schema.Get(type) : null;
        var left = shape is null ? DefinitionValues.Items(type, before) : shape.TakeApart(before);
        var right = shape is null ? DefinitionValues.Items(type, after) : shape.TakeApart(after);
        Assert.Equal(left?.Length, right?.Length);
        if (left is null)
            return;
        for (var i = 0; i < left.Length; i++)
            SameParts(left[i], right![i]);
    }
}
