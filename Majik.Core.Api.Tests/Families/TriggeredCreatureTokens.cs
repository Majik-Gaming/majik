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
            permanent.Name.Should().Be($"{Subtype} Token", "CR 111.4: the line gives a subtype and no explicit name");
            permanent.Controller.Should().BeSameAs(creator);
            permanent.Owner.Should().BeSameAs(creator);
            CurrentTypes.Types(permanent).Should().ContainSingle().Which.Should().Be(CardType.Creature);
            permanent.GetEffectiveSubtypes().Should().ContainSingle().Which.Should().Be(Subtype);
            permanent.GetEffectiveColors().Should().ContainSingle().Which.Should().Be(Color);
            permanent.GetEffectivePower().Should().Be(Power);
            permanent.GetEffectiveToughness().Should().Be(Toughness);
            permanent.HasEffectiveKeyword("Flying").Should().Be(Flying);
        }
    }
}
