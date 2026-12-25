using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Several targets in one slot and "and/or" nouns (CR 115.1, 601.2c): every count with every noun form, read and
/// printed back exactly.</summary>
[Trait("NotAGuard", "reads and prints target phrases")]
public sealed class SeveralTargetPhraseTests
{
    private static TargetSpec? Read(string phrase) => Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new(phrase));

    private static readonly (string Words, int Min, int Max)[] Counts =
    [
        ("one or two", 1, 2), ("one, two, or three", 1, 3), ("two", 2, 2), ("up to two", 0, 2), ("three", 3, 3),
        ("up to seven", 0, 7), ("seven", 7, 7), ("any number of", 0, int.MaxValue),
    ];

    private static readonly string[] Nouns =
    [
        "creatures", "permanents", "artifacts", "enchantments", "lands", "planeswalkers", "Equipment", "Elves",
        "attacking creatures", "artifact creatures", "nonland permanents", "creature tokens",
        "artifacts and/or enchantments", "artifacts and/or creatures", "creatures and/or planeswalkers",
        "Klingons and/or Warriors you control", "Vehicles and/or creatures you control", "creatures you don't control",
        "creatures an opponent controls", "creatures your opponents control", "lands you control", "Goblin or Orc creatures",
    ];

    public static TheoryData<string, int, int> Phrases()
    {
        var data = new TheoryData<string, int, int>();
        foreach (var (count, min, max) in Counts)
            foreach (var noun in Nouns)
                data.Add($"{count} target {noun}", min, max);
        return data;
    }

    [Theory]
    [MemberData(nameof(Phrases))]
    public void EveryCountWithEveryNoun_ReadsAndPrints(string phrase, int min, int max)
    {
        var spec = Read(phrase);

        spec.Should().NotBeNull();
        (spec!.Min, spec.Max).Should().Be((min, max));
        Grammar.Engine.Start().Render(NodeKind.Filter, spec).Should().Be(phrase);
    }

    [Fact]
    public void AndOr_IsEitherNoun_AndTheControllerBelongsToBoth()
    {
        var spec = Read("one or two target Klingons and/or Warriors you control")!;

        ((ZoneSelector)spec.Filter).Filter.Should().Be(
            (ObjectFilter.Is(CardSubtype.Klingon) | ObjectFilter.Is(CardSubtype.Warrior)) & ObjectFilter.YouControl);
    }

    [Theory]
    [InlineData("target creature and/or planeswalker")]
    [InlineData("up to one target artifact and/or creature")]
    [InlineData("two target artifacts or enchantments")]
    [InlineData("two target artifacts, creatures, and/or lands")]
    [InlineData("two target creatures from a single graveyard")]
    [InlineData("two target creatures controlled by different players")]
    [InlineData("two target creatures and/or other planeswalkers")]
    [InlineData("target creature your opponents control")]
    [InlineData("each of up to two target creatures")]
    [InlineData("two targets divided")]
    [InlineData("one or three target creatures")]
    public void UnreadWordings_StayUnread(string phrase) => Read(phrase).Should().BeNull();

    [Fact]
    public void ADefinitionKeepsTheOpponentsPlural()
    {
        var spec = Read("up to two target creatures your opponents control")!;

        var source = TargetSpecSource.TryWrite(Majik.Core.CardText.Families.TargetPhraseFamily.DescribeOpponents(spec with { Description = "" }));
        source.Should().Contain("DescribeOpponents");
    }
}
