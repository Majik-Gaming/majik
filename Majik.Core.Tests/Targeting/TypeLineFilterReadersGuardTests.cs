using System.Reflection;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Targeting;

/// <summary>
/// A quality of the type line (CR 205) that one list of filters knows is known by all of them. The engine has many methods that
/// say of a filter whether they can read it, what it reads or how it is written, each with its own list of kinds. This finds
/// them by their shape, so a new list is asked as well. Where a card type, a subtype and a supertype all get the same answer,
/// every other kind that reads only the type line gets it too: a kind left out of one list fails here with the name of the list.
/// <para>A quality that is a union of kinds there are ("outlaw", "modified") needs no kind of its own: the lists read through
/// "and", "or" and "not".</para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class TypeLineFilterReadersGuardTests
{
    private const CharacteristicSet TypeLine = CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes;

    private static readonly ObjectFilter[] Elementary =
        [ObjectFilter.Is(CardType.Enchantment), ObjectFilter.Is(CardSubtype.Elf), ObjectFilter.Is(CardSupertype.Legendary)];

    // These ask something of the source or of what it is attached to as well.
    private static readonly Type[] AsksAnotherObject = [typeof(ObjectFilter.HasChosenCreatureType), typeof(ObjectFilter.SharesTypeWithHost)];

    // A phrase that has no word for the negation: the sweep's own qualifier says "that's not historic".
    private static readonly string[] NoSuchWord = ["TargetPhraseFamily.WriteFilter: not IsHistoricObject"];

    private static readonly (string Name, Func<ObjectFilter, ObjectFilter> Make)[] Forms =
        [("", f => f), ("not ", f => !f), ("creature and ", f => ObjectFilter.Is(CardType.Creature) & f)];

    [Fact]
    public void EveryListOfFiltersKnowsEveryQualityOfTheTypeLine()
    {
        var qualities = Qualities();
        qualities.Should().Contain(ObjectFilter.Historic);
        var asked = 0;
        var missing = new List<string>();
        foreach (var list in Lists())
            foreach (var flags in Flags(list))
                foreach (var (form, make) in Forms)
                {
                    var known = Elementary.Select(f => Answer(list, make(f), flags)).Distinct().ToList();
                    if (known.Count != 1) continue; // the list tells the three apart
                    asked++;
                    missing.AddRange(qualities.Where(quality => Answer(list, make(quality), flags) != known[0])
                        .Select(quality => $"{list.DeclaringType!.Name}.{list.Name}: {form}{quality.GetType().Name}"));
                }

        asked.Should().BeGreaterThan(200, "the lists are found by their shape");
        missing.Distinct().Except(NoSuchWord).Should().BeEmpty(
            "a list that knows card types, subtypes and supertypes knows each quality made of them");
    }

    // CR 106.12, 608.2h.
    [Fact]
    public void ATappedPermanentThatLeftIsAskedWhetherItWasHistoric()
    {
        using var game = new TestGame();
        var plain = (Permanent)game.Place(game.Alice, "Forest");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Artifact));
        TapFacts.Reads(ObjectFilter.Historic).Should().BeTrue();
        TapFacts.Matches(ObjectFilter.Historic, plain, plain.Ref).Should().BeFalse();
        TapFacts.Matches(ObjectFilter.Historic, land, null).Should().BeTrue();

        var tapped = land.Ref;
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(land, ZoneType.Battlefield, ZoneType.Graveyard);
        CurrentCharacteristics.HasType(land, CardType.Artifact).Should().BeFalse();
        TapFacts.Matches(ObjectFilter.Historic, land, tapped).Should().BeTrue();
    }

    private static List<ObjectFilter> Qualities() =>
        [.. typeof(ObjectFilter).Assembly.GetTypes()
            .Where(kind => !kind.IsAbstract && kind.IsSubclassOf(typeof(ObjectFilter)) && !AsksAnotherObject.Contains(kind)
                && !Elementary.Any(f => f.GetType() == kind)
                && !kind.GetProperties().Any(p => p.PropertyType == typeof(ObjectFilter)))
            .Select(Make)
            .Where(filter => filter.Reads != CharacteristicSet.None && (filter.Reads & ~TypeLine) == 0)];

    private static ObjectFilter Make(Type kind)
    {
        var constructor = kind.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .First(c => c.GetParameters() is not [{ } only] || only.ParameterType != kind);
        return (ObjectFilter)constructor.Invoke([.. constructor.GetParameters()
            .Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)]);
    }

    private static IEnumerable<MethodInfo> Lists() => typeof(ObjectFilter).Assembly.GetTypes()
        .Where(type => !type.ContainsGenericParameters)
        .SelectMany(type => type.GetMethods(
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(method => method is { IsGenericMethodDefinition: false, IsSpecialName: false } && method.ReturnType != typeof(void)
            && method.GetParameters() is [{ } first, .. var rest] && first.ParameterType == typeof(ObjectFilter)
            && rest.All(p => p.ParameterType == typeof(bool)));

    private static IEnumerable<object[]> Flags(MethodInfo list)
    {
        var count = list.GetParameters().Length - 1;
        for (var bits = 0; bits < 1 << count; bits++)
            yield return [.. Enumerable.Range(0, count).Select(i => (object)((bits >> i & 1) == 1))];
    }

    // The words of two kinds differ; that there are words is what they have in common.
    private static string Answer(MethodInfo list, ObjectFilter filter, object[] flags)
    {
        try
        {
            return list.Invoke(null, [filter, .. flags]) switch
            {
                null => "nothing", bool said => said.ToString(), Enum value => value.ToString(), var other => other.GetType().Name,
            };
        }
        catch (TargetInvocationException refused)
        {
            return $"refused with {refused.InnerException!.GetType().Name}";
        }
    }
}
