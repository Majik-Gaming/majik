using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The characteristics a printed token instruction promises. The expected values come from the proof's words,
/// independently of the effect reader and of the token creation path (CR 111.2, 111.3).</summary>
internal sealed partial record TriggeredCreatureToken(int Power, int Toughness, ManaColor Color, CardSubtype Subtype, bool Flying, int Count = 1)
{
    /// <summary>What a step of a joined instruction may also print (CR 111.3, 111.4).</summary>
    public ManaColor? SecondColor { get; init; }
    public CardSubtype? SecondSubtype { get; init; }
    public CardType? SecondType { get; init; }
    public bool Vigilance { get; init; }

    [GeneratedRegex(@"^create (?<n>a|two|three|four) (?<p>\d+)/(?<t>\d+) (?<c>\w+)(?: and (?<c2>\w+))? (?<s>[A-Z]\w+)(?: (?<s2>[A-Z]\w+))?"
        + @"(?: (?<type>enchantment|artifact))? creature tokens?(?: with (?<kw>flying|vigilance))?$")]
    private static partial Regex Step();

    internal static TriggeredCreatureToken? ReadStep(string text)
    {
        var m = Step().Match(text);
        if (!m.Success) return null;
        var count = m.Groups["n"].Value switch { "two" => 2, "three" => 3, "four" => 4, _ => 1 };
        return new(int.Parse(m.Groups["p"].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups["t"].Value, CultureInfo.InvariantCulture),
            Enum.Parse<ManaColor>(m.Groups["c"].Value, ignoreCase: true), Enum.Parse<CardSubtype>(m.Groups["s"].Value),
            m.Groups["kw"].Value == "flying", count)
        {
            SecondColor = m.Groups["c2"].Success ? Enum.Parse<ManaColor>(m.Groups["c2"].Value, ignoreCase: true) : null,
            SecondSubtype = m.Groups["s2"].Success ? Enum.Parse<CardSubtype>(m.Groups["s2"].Value) : null,
            SecondType = m.Groups["type"].Success ? Enum.Parse<CardType>(m.Groups["type"].Value, ignoreCase: true) : null,
            Vigilance = m.Groups["kw"].Value == "vigilance",
        };
    }

    [GeneratedRegex(@"^create (a|two|three|four) (\d+)/(\d+) (\w+) (\w+) creature token(s)?( with flying)?$")]
    private static partial Regex Effect();

    internal static TriggeredCreatureToken? Read(string text)
    {
        var match = Effect().Match(text);
        var count = match.Groups[1].Value switch { "two" => 2, "three" => 3, "four" => 4, _ => 1 };
        return match.Success && (count > 1) == match.Groups[6].Success ? new(
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
            Enum.Parse<ManaColor>(match.Groups[4].Value, ignoreCase: true),
            Enum.Parse<CardSubtype>(match.Groups[5].Value), match.Groups[7].Success, count) : null;
    }

    internal void Compare(Player creator, IEnumerable<Permanent> newPermanents, int expectedCount)
    {
        var created = newPermanents.ToArray();
        created.Should().HaveCount(expectedCount);
        foreach (var permanent in created)
        {
            permanent.IsToken.Should().BeTrue();
            permanent.Name.Should().Be(SecondSubtype is { } second ? $"{Subtype} {second} Token" : $"{Subtype} Token", "CR 111.4: the line gives a subtype and no explicit name");
            permanent.Controller.Should().BeSameAs(creator);
            permanent.Owner.Should().BeSameAs(creator);
            CurrentTypes.Types(permanent).Should().BeEquivalentTo(new CardType?[] { CardType.Creature, SecondType }.OfType<CardType>());
            permanent.GetEffectiveSubtypes().Should().BeEquivalentTo(new CardSubtype?[] { Subtype, SecondSubtype }.OfType<CardSubtype>());
            permanent.GetEffectiveColors().Should().BeEquivalentTo(new ManaColor?[] { Color, SecondColor }.OfType<ManaColor>());
            permanent.GetEffectivePower().Should().Be(Power);
            permanent.GetEffectiveToughness().Should().Be(Toughness);
            permanent.HasEffectiveKeyword("Flying").Should().Be(Flying);
            permanent.HasEffectiveKeyword("Vigilance").Should().Be(Vigilance);
        }
    }
}
