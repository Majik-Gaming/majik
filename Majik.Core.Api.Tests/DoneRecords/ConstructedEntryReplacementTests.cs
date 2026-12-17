using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>#6489 — what <see cref="ConstructedEntryReplacements"/> refuses of an installed tapped entry.</summary>
[Trait("Category", "Guard")]
public sealed class ConstructedEntryReplacementTests
{
    private const string Name = "Abandoned Campground";

    private static readonly CardEntity Row = EmbeddedCardRepository.Shared.GetByName(Name)!;

    [Fact]
    public void TheNamedBuild_IsOneMatchingReplacement() => Check((_, installed) => installed).Should().BeEmpty();

    public static TheoryData<string> Mutations() => new(
        "omitted", "installed twice", "one less", "one more", "a callback", "a choice", "unconditional",
        "another face", "another card's", "one shot");

    [Theory]
    [MemberData(nameof(Mutations))]
    public void ABrokenInstallation_NamesTheCardAndTheLine(string mutation)
    {
        var problems = Check((card, installed) => mutation switch
        {
            "omitted" => [],
            "installed twice" => [.. installed, On(card, 0, Condition(card, 13))],
            "one less" => [On(card, 0, Condition(card, 12))],
            "one more" => [On(card, 0, Condition(card, 14))],
            "a callback" => [On(card, 0, new ConditionalEntersTappedReplacement(card, (_, _) => true))],
            "a choice" => [On(card, 0, new ConditionalEntersTappedReplacement(card, (_, _, _) => ValueTask.FromResult(true)))],
            "unconditional" => [On(card, 0, new EntersTappedReplacement(card))],
            "another face" => [On(card, 1, Condition(card, 13))],
            "another card's" => [],
            _ => [On(card, 0, new LambdaReplacement<ZoneMoveIntent>((_, _) => true, (move, _) => move, oneShot: true,
                tag: Condition(card, 13)))],
        });

        problems.Should().NotBeEmpty().And.Contain(p => p.Contains(Name, StringComparison.Ordinal)
            && p.Contains("line 1", StringComparison.Ordinal));
    }

    private static ConditionalEntersTappedReplacement Condition(Card card, int life) => new(card, new APlayerHasLifeAtMost(life));

    private static IReplacementEffect<ZoneMoveIntent> On(Card card, int face, IReplacementEffect<ZoneMoveIntent> effect) =>
        new FaceReplacement<ZoneMoveIntent>(card, face, effect);

    private static List<string> Check(
        Func<Card, List<IReplacementEffect<ZoneMoveIntent>>, List<IReplacementEffect<ZoneMoveIntent>>> mutate)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Name, ZoneType.Hand);
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[card].ToList();
        var (problems, compared) = ConstructedEntryReplacements.Check(Row, card, CardRecords.All[Name],
            mutate(card, installed), unconditional: true);
        compared.Should().Be(1);
        return problems;
    }
}
