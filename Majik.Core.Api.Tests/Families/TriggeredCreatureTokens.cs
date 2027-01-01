using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The characteristics a printed token instruction promises. The expected values come from the proof's words,
/// independently of the effect reader and of the token creation path (CR 111.2, 111.3). The first colour, the first subtype
/// and flying are what most lines print; <see cref="Colors"/>, <see cref="Subtypes"/> and <see cref="Keywords"/> hold all of
/// them.</summary>
internal sealed partial record TriggeredCreatureToken(int Power, int Toughness, ManaColor Color, CardSubtype Subtype, bool Flying, int Count = 1)
{
    public ManaColor[] Colors { get; init; } = [Color];
    public CardSubtype[] Subtypes { get; init; } = [Subtype];
    public CardType? SecondType { get; init; }
    public string? PrintedName { get; init; }
    public bool Legendary { get; init; }

    /// <summary>"Create a tapped ..." (CR 110.5b).</summary>
    public bool Tapped { get; init; }
    public string[] Keywords { get; init; } = Flying ? ["Flying"] : [];

    // CR 702: the keywords a token is checked for, so that one the line does not print is seen missing.
    private static readonly string[] Checked =
    [
        "Flying", "Reach", "Vigilance", "Trample", "Haste", "First strike", "Double strike", "Deathtouch", "Lifelink",
        "Menace", "Hexproof", "Indestructible", "Defender", "Prowess", "Changeling", "Forestwalk", "Islandwalk",
    ];

    private static readonly string[] Numbers = ["a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    [GeneratedRegex(@"^create (?<n>a|an|two|three|four|five|six|seven|eight|nine|ten) (?<tapped>tapped )?(?<p>\d+)/(?<t>\d+) "
        + @"(?<c>colorless|(?:white|blue|black|red|green)(?:(?:, and |, | and )(?:white|blue|black|red|green))*) "
        + @"(?<s>[A-Z][A-Za-z'-]*(?: [A-Z][A-Za-z'-]*)*) (?:(?<type>artifact|enchantment) )?creature token(?<plural>s)?"
        + @"(?: with (?<kw>[a-z][a-z, ]*))?$")]
    private static partial Regex Effect();

    private static string[] Listed(string list) => list.Split([", and ", ", ", " and "], StringSplitOptions.None);

    internal static TriggeredCreatureToken? Read(string text)
    {
        var m = Effect().Match(text);
        if (!m.Success) return null;
        var number = m.Groups["n"].Value;
        var count = number == "an" ? 1 : Array.IndexOf(Numbers, number) + 1;
        if ((count > 1) != m.Groups["plural"].Success) return null;
        var colors = m.Groups["c"].Value == "colorless"
            ? []
            : Listed(m.Groups["c"].Value).Select(c => Enum.Parse<ManaColor>(c, ignoreCase: true)).ToArray();
        var subtypes = m.Groups["s"].Value.Replace("Time Lord", "TimeLord", StringComparison.Ordinal).Split(' ')
            .Select(s => Enum.Parse<CardSubtype>(s.Replace("-", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal)))
            .ToArray();
        var keywords = m.Groups["kw"].Success
            ? Listed(m.Groups["kw"].Value).Select(k => char.ToUpperInvariant(k[0]) + k[1..]).ToArray()
            : [];
        if (keywords.Except(Checked).Any()) return null;
        return new(int.Parse(m.Groups["p"].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups["t"].Value, CultureInfo.InvariantCulture),
            colors.FirstOrDefault(), subtypes[0], keywords.Contains("Flying"), count)
        {
            Colors = colors,
            Subtypes = subtypes,
            SecondType = m.Groups["type"].Success ? Enum.Parse<CardType>(m.Groups["type"].Value, ignoreCase: true) : null,
            Keywords = keywords,
            Tapped = m.Groups["tapped"].Success,
        };
    }

    // current: the size after the effects the game put on the token; left out, it is the token's own size or larger.
    internal void Compare(Player creator, IEnumerable<Permanent> newPermanents, int expectedCount, (int Power, int Toughness)? current = null)
    {
        var created = newPermanents.ToArray();
        created.Should().HaveCount(expectedCount);
        foreach (var permanent in created)
        {
            permanent.IsToken.Should().BeTrue();
            if (Tapped) permanent.IsTapped.Should().BeTrue("the instruction makes it tapped");
            permanent.Name.Should().Be(PrintedName ?? string.Join(' ', Subtypes.Select(SubtypeNames.Printed)) + " Token",
                "CR 111.4: the instruction names this token");
            CurrentCharacteristics.HasSupertype(permanent, CardSupertype.Legendary).Should().Be(Legendary);
            permanent.Controller.Should().BeSameAs(creator);
            permanent.Owner.Should().BeSameAs(creator);
            CurrentCharacteristics.Types(permanent).Should().BeEquivalentTo(new CardType?[] { CardType.Creature, SecondType }.OfType<CardType>());
            if (Keywords.Contains("Changeling")) Changeling.IsEveryCreatureType(permanent).Should().BeTrue();
            else permanent.GetEffectiveSubtypes().Should().BeEquivalentTo(Subtypes);
            permanent.GetEffectiveColors().Should().BeEquivalentTo(Colors);
            // CR 111.3: the size the line gives is the token's own; its creator's static ability may still add to it.
            permanent.PrintedPowerToughness.Should().Be((Power, Toughness));
            if (current is { } size)
            {
                (permanent.GetEffectivePower(), permanent.GetEffectiveToughness()).Should().Be(size);
            }
            else
            {
                permanent.GetEffectivePower().Should().BeGreaterThanOrEqualTo(Power);
                permanent.GetEffectiveToughness().Should().BeGreaterThanOrEqualTo(Toughness);
            }
            // A keyword the line does not print is not the token's own: another permanent may still give one.
            var abilities = permanent.Abilities;
            var grants = permanent.ActiveEffects?.GrantedAbilityObjects(permanent);
            var own = abilities.OfType<Majik.Core.Abilities.KeywordAbility>()
                .Where(ability => grants?.Contains(ability) != true).Select(ability => ability.Keyword).ToHashSet();
            foreach (var keyword in Checked)
                if (!Keywords.Contains(keyword)) own.Should().NotContain(keyword);
                else if (keyword != "Changeling") permanent.HasEffectiveKeyword(keyword).Should().BeTrue(keyword);
        }
    }
}
