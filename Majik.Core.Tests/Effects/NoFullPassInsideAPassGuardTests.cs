using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Tests.Layers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// CR 613.1, 613.6 — a read made inside a layer pass stops at the layer that settles the characteristic. A read
/// that runs a full pass from inside a pass re-enters it for the permanent being computed, and the printed value
/// stands in for the right one. By running: every kind of filter and quantity is evaluated from a layer 7c static,
/// and no nested full pass may be counted. By reading: no effect class calls a full-pass entry point from
/// <c>IsActive</c>, <c>AppliesTo</c> or <c>Apply</c>. What is left reads power or toughness (majik#5949); both lists
/// only shrink.
/// </summary>
[Trait("Category", "Guard")]
public sealed class NoFullPassInsideAPassGuardTests
{
    // Reads of power or toughness, which a full pass alone settles today.
    private const string PowerReads = "majik#5949, Project item 341744104";

    // Each kind that still runs a full pass inside a pass, with the item that ends it.
    private static readonly Dictionary<string, string> Nesting = new()
    {
        ["controls the greatest power"] = PowerReads,
        ["exact power and toughness"] = PowerReads,
        ["greatest power"] = PowerReads,
        ["power at least"] = PowerReads,
        ["power at most"] = PowerReads,
        ["power equals toughness"] = PowerReads,
        ["power greater than the source"] = PowerReads,
        ["power less than the source"] = PowerReads,
        ["toughness at least"] = PowerReads,
        ["toughness at most"] = PowerReads,
        ["you control total power"] = PowerReads,
    };

    // Kinds the layer pass of the live game refuses outright, so they read nothing there.
    private static readonly HashSet<string> Refused = ["card types among", "a spell's mana value", "base power and toughness"];

    private static IEnumerable<(string Name, ObjectFilter Filter)> FilterCases() =>
        CharacteristicSetGuardTests.Filters()
            .Select(row => ((string)row[0], (ObjectFilter)row[1]))
            .Concat(
            [
                ("a legendary you control", ObjectFilter.YouControlA(ObjectFilter.Is(CardSupertype.Legendary))),
                ("unblocked", ObjectFilter.Unblocked),
                ("another snow land", ObjectFilter.YouControlA(
                    ObjectFilter.Is(CardSupertype.Snow) & ObjectFilter.Is(CardType.Land) & ObjectFilter.Other)),
                ("an opponent controls", new ObjectFilter.ControlledByAnOpponent()),
                ("an opponent controls a creature", new ObjectFilter.AnyOpponentWith(
                    ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Creature)))),
                ("you've cast an instant or sorcery spell this turn", new ObjectFilter.TurnCountAtLeast(
                    new QuantityDef.TurnCount(QuantityDef.TurnFact.InstantOrSorcerySpellsCast), 1)),
                ("you've gained life this turn", new ObjectFilter.LiveLifeGainedAtLeast(1)),
                ("controls the greatest power", ObjectFilter.YouControlAGreatestPowerCreature),
                ("controls more creatures than the other combatant", new ObjectFilter.ControlsMoreThanCombatOpponent(CardType.Creature)),
                ("controls the most creatures", new ObjectFilter.ControlsMostPermanents(CardType.Creature)),
                ("controls creatures of one type", new ObjectFilter.ControlsCreaturesOfOneType(2)),
                ("each hand is empty", ConditionDef.PlayerCount.EveryHandEmpty.AsFilter()),
                ("you have 10 or less life", new ConditionDef.PlayerCount(ConditionDef.CountSubject.You,
                    ConditionDef.CountMeasure.Life, ConditionDef.CountComparison.AtMost, 10).AsFilter()),
                ("a library is small", ObjectFilter.ALibraryHasAtMost(3)),
                ("an opponent was dealt damage", ObjectFilter.AnOpponentWasDealtDamage(1)),
                ("its controller was dealt combat damage by the source", ObjectFilter.ControllerDealtCombatDamageBySource),
                ("you attacked with creatures", ObjectFilter.YouAttackedWithCreatures(1)),
                ("a card's mana value", ObjectFilter.CardManaValueAtMost(3)),
                ("a spell's mana value", ObjectFilter.SpellManaValueAtMost(3)),
                ("put into a graveyard from the battlefield this turn", new ObjectFilter.GraveyardArrival(ZoneType.Battlefield)),
            ]);

    private static IEnumerable<(string Name, Quantity Quantity)> QuantityCases() =>
        CharacteristicSetGuardTests.Quantities()
            .Select(row => ((string)row[0], (Quantity)row[1]))
            .Concat([("a count of legends", Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardSupertype.Legendary))))]);

    // Two creatures and a source; the effect is read while each of them is computed.
    private static int NestedPasses(Func<Permanent, ContinuousEffect> effect, bool checkHistoric = false, bool opponentsTurn = false,
        bool checkAttachment = false, bool checkUnblocked = false)
    {
        using var game = new TestGame();
        if (opponentsTurn) game.SetTurn(game.Bob);
        game.Bob.LoseLife(1);
        var first = game.Place(game.Alice, new Creature("First", "1G", 2, 2, supertypes: [CardSupertype.Legendary]));
        var second = game.Place(game.Bob, new Creature("Second", "1R", 3, 3));
        var third = game.Place(game.Alice, new Creature("Third", "1G", 1, 1));
        game.Place(game.Alice, new Land("Snow Land", [CardSupertype.Snow]));
        var effects = game.Services.Effects;
        var permanents = new List<Permanent> { first, second, third };
        if (checkAttachment)
        {
            var blade = game.Place(game.Alice, new Artifact("Blade", "{2}"));
            blade.AttachTo(first);
            permanents.Add(blade);
        }
        if (checkHistoric)
        {
            permanents.Add(game.Place(game.Alice, new Artifact("Artifact", "{2}")));
            permanents.Add(game.Place(game.Alice, new Enchantment("Saga", "{2}", subtypes: [CardSubtype.Saga])));
            effects.Register(TypeEffects.AddType(second, CardType.Artifact));
        }
        if (checkUnblocked)
        {
            LiveAttack.Declare(game.Alice, game.Bob, first, third);
            LiveAttack.Block(second, first);
        }
        third.ChoicesToWrite.Color = ManaColor.Green;
        effects.Register(effect(third));
        foreach (var permanent in permanents)
        {
            effects.BumpGeneration();
            effects.Compute(permanent);
        }
        return effects.NestedFullPasses;
    }

    // Passes is null for a kind the live pass refuses.
    private static IEnumerable<(string Name, int? Passes)> Run() =>
        FilterCases()
            .Select(c => (c.Name, Attempt(source => new DefinedStaticEffect(
                ContinuousEffectDefOf(Selector.Permanents(c.Filter)), Layer.PT_Modify, source),
                checkHistoric: c.Filter is ObjectFilter.IsHistoricObject, opponentsTurn: c.Filter is ObjectFilter.InAnotherTurn,
                checkAttachment: c.Filter is ObjectFilter.AttachedToMatching, checkUnblocked: c.Filter is ObjectFilter.IsUnblockedNow)))
            .Concat(QuantityCases().Select(c => (c.Name, Attempt(source => new DefinedStaticEffect(
                ContinuousEffectDef.Of(Selector.Source,
                    new LayerPart.PtModify(new PtFormula(c.Quantity, 0))), Layer.PT_Modify, source)))));

    private static int? Attempt(Func<Permanent, ContinuousEffect> effect, bool checkHistoric = false, bool opponentsTurn = false,
        bool checkAttachment = false, bool checkUnblocked = false)
    {
        try { return NestedPasses(effect, checkHistoric, opponentsTurn, checkAttachment, checkUnblocked); }
        catch (NotSupportedException) { return null; }
    }

    private static ContinuousEffectDef ContinuousEffectDefOf(Selector affects) =>
        ContinuousEffectDef.Of(affects, new LayerPart.PtModify(new PtFormula(1, 1)));

    [Fact]
    public void NoFilterOrQuantity_RunsAFullPassInsideAPass_ButTheListed()
    {
        var results = Run().ToList();
        var found = results.Where(c => c.Passes > 0).Select(c => c.Name).Order(StringComparer.Ordinal).ToList();

        results.Where(c => c.Passes is null).Select(c => c.Name).Should().BeEquivalentTo(Refused);
        found.Should().BeEquivalentTo(Nesting.Keys,
            "a read inside a pass stops at the layer that settles it; a kind that no longer nests leaves the list");
    }

    [Fact]
    public void EveryKindOfFilterAndQuantityHasACase()
    {
        var filters = new HashSet<Type>();
        foreach (var (_, filter) in FilterCases()) Walk(filter);
        filters.Should().Contain(Kinds(typeof(ObjectFilter))
            .Where(t => !t.IsAbstract), "a new kind of filter needs a case");

        QuantityCases().Select(c => c.Quantity.GetType()).Concat([typeof(Quantity.CustomQuantity)])
            .Should().Contain(Kinds(typeof(Quantity)), "a new kind of quantity needs a case");

        void Walk(ObjectFilter filter)
        {
            filters.Add(filter.GetType());
            foreach (var inner in filter.GetType().GetProperties().Where(p => p.PropertyType == typeof(ObjectFilter)))
                Walk((ObjectFilter)inner.GetValue(filter)!);
        }
    }

    private static IEnumerable<Type> Kinds(Type closedSet) =>
        closedSet.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(t => t.IsSubclassOf(closedSet));

    /// <summary>The counter proves itself, on a read of another permanent: it raises no fault.</summary>
    [Fact]
    public void TheCounter_CountsAFullPassForAnotherPermanent()
    {
        NestedPasses(source => new ReadsAnother(source)).Should().BePositive();
    }

    // ---- by reading ----

    private static readonly string[] ServiceEntryPoints =
    [
        "Compute", "EffectiveManaCost", "ComputePowerToughness", "ContainsKeyword", "CountKeywordInstances",
        "KeywordValuesOf", "LandwalkKeywordsOf", "MatchingLandwalksOf", "DamageCharacteristicsOf", "HasSettledType",
        "HasSettledColor", "BaseSizeOf",
    ];

    private static readonly string[] PermanentEntryPoints =
        ["GetEffectiveManaCost", "GetEffectivePower", "GetEffectiveToughness"];

    private static IEnumerable<Type> EffectClasses() =>
        typeof(ContinuousEffect).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true } && typeof(ContinuousEffect).IsAssignableFrom(t));

    [Fact]
    public void TheScan_FindsTheEffectClasses() => EffectClasses().Count().Should().BeGreaterThan(10);

    [Fact]
    public void NoEffectClass_CallsAFullPassFromInsideThePass() =>
        EffectClasses().SelectMany(Calls).Order(StringComparer.Ordinal).Should().BeEmpty(
            "read the layer that settles the characteristic (EffectiveTypes, EffectiveSubtypes, EffectiveColors, ...)");

    [Fact]
    public void TheScan_CatchesACallInAHelperAndInALambda() =>
        Calls(typeof(ReadsAnother)).Should().NotBeEmpty();

    /// <summary>A card's effect is nested in its factory and may ask a helper of the factory (Wild Nacatl).</summary>
    [Fact]
    public void TheScan_CatchesACallInAHelperOfTheEnclosingClass() =>
        Calls(typeof(ReadsThroughTheEnclosingClass)).Should().NotBeEmpty();

    private static IEnumerable<string> Calls(Type effect)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var pending = new Stack<MethodBase>();
        for (var type = effect; type is not null && type != typeof(ContinuousEffect); type = type.BaseType)
            foreach (var method in type.GetMethods(all))
                if (method.Name is "IsActive" or "AppliesTo" or "Apply") pending.Push(method);

        var seen = new HashSet<MethodBase>();
        while (pending.TryPop(out var method))
        {
            if (!seen.Add(method)) continue;
            foreach (var (code, token) in CompiledCode.Instructions(method))
            {
                if (code != OpCodes.Call && code != OpCodes.Callvirt && code != OpCodes.Ldftn) continue;
                var target = method.Module.ResolveMethod(token, method.DeclaringType?.GetGenericArguments(),
                    method is MethodInfo { IsGenericMethod: true } ? method.GetGenericArguments() : null)!;
                if (IsEntryPoint(target)) yield return $"{effect.FullName}: {target.DeclaringType!.Name}.{target.Name}";
                else if (IsWithin(target.DeclaringType, effect)) pending.Push(target);
            }
        }
    }

    private static bool IsEntryPoint(MethodBase target) =>
        target.DeclaringType == typeof(ContinuousEffectsService) && ServiceEntryPoints.Contains(target.Name)
        || typeof(Permanent).IsAssignableFrom(target.DeclaringType) && PermanentEntryPoints.Contains(target.Name)
        || target.DeclaringType == typeof(Creature) && target.Name is "get_Power" or "get_Toughness";

    // The effect's own methods, those it inherits from an effect base, its closures, and those of the class it is nested in.
    private static bool IsWithin(Type? declaring, Type effect)
    {
        if (declaring is not null && Outermost(declaring) == Outermost(effect)) return true;
        for (var outer = declaring; outer is not null; outer = outer.DeclaringType)
            if (outer != typeof(ContinuousEffect) && outer.IsAssignableFrom(effect)) return outer != typeof(object);
        return false;
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type;
    }

    private static bool Flies(Permanent permanent) => permanent.ActiveEffects!.Compute(permanent).Keywords.Contains("Flying");

    private sealed class ReadsThroughTheEnclosingClass(Permanent other) : ContinuousEffect
    {
        public override Layer Layer => Layer.PT_Modify;
        public override bool AppliesTo(Creature creature) => Flies(other);
        public override void Apply(CreatureCharacteristics chars) { }
    }

    private sealed class ReadsAnother(Permanent other) : ContinuousEffect
    {
        public override Layer Layer => Layer.PT_Modify;

        public override bool AppliesTo(Creature creature) =>
            !ReferenceEquals(creature, other) && Enumerable.Range(0, 1).Any(_ => Read(creature) >= 0);

        private int Read(Creature creature) => other.ActiveEffects!.Compute(other).Keywords.Contains("Flying")
            && creature.Zone == Majik.Core.Zones.ZoneType.Battlefield ? 1 : 0;

        public override void Apply(CreatureCharacteristics chars) { }
    }
}
