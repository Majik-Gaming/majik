using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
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
    public void TheNamedBuild_IsOneMatchingReplacement() => Check((_, _, installed) => installed).Should().BeEmpty();

    public static TheoryData<string> Mutations() => new(
        "omitted", "installed twice", "one less", "one more", "a callback", "a choice", "unconditional",
        "another face", "another card's", "wrong wrapper", "forged tag", "one shot");

    [Theory]
    [MemberData(nameof(Mutations))]
    public void ABrokenInstallation_NamesTheCardAndTheLine(string mutation)
    {
        var problems = Check((card, neighbour, installed) => mutation switch
        {
            "omitted" => [],
            "installed twice" => [.. installed, On(card, 0, Condition(card, 13))],
            "one less" => [On(card, 0, Condition(card, 12))],
            "one more" => [On(card, 0, Condition(card, 14))],
            "a callback" => [On(card, 0, new ConditionalEntersTappedReplacement(card, (_, _) => true))],
            "a choice" => [On(card, 0, new ConditionalEntersTappedReplacement(card, (_, _, _) => ValueTask.FromResult(true)))],
            "unconditional" => [On(card, 0, new EntersTappedReplacement(card))],
            "another face" => [On(card, 1, Condition(card, 13))],
            "another card's" => [On(card, 0, Condition(neighbour, 13))],
            "wrong wrapper" => [On(neighbour, 0, Condition(card, 13))],
            "forged tag" => [On(card, 0, new LambdaReplacement<ZoneMoveIntent>((_, _) => true, (move, _) => move,
                tag: Condition(card, 13), entryAbilitySource: card))],
            _ => [On(card, 0, new LambdaReplacement<ZoneMoveIntent>((_, _) => true, (move, _) => move, oneShot: true,
                tag: Condition(card, 13)))],
        });

        problems.Should().NotBeEmpty().And.Contain(p => p.Contains(Name, StringComparison.Ordinal)
            && p.Contains("line 1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Blackcleave Cliffs")]
    [InlineData("Deserted Beach")]
    [InlineData("Canopy Vista")]
    [InlineData("Gingerbread Cabin")]
    [InlineData("Arena of Glory")]
    [InlineData("Clifftop Retreat")]
    public void LegacyConditions_RequireTheirPrintedBoundary(string name)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[card];
        var check = ConstructedEntryReplacements.Check(row, card, installed, unconditional: false);
        check.Compared.Should().Be(1);
        check.Problems.Should().BeEmpty();

        var wrong = new ConditionalEntersTappedReplacement(card, (_, _) => true);
        ConstructedEntryReplacements.Check(row, card, [wrong], unconditional: false).Problems.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("as printed", true)]
    [InlineData("one fewer", false)]
    [InlineData("one more", false)]
    [InlineData("wrong subtype", false)]
    [InlineData("wrong player", false)]
    [InlineData("or fewer", false)]
    public void ASubtypeCountCondition_IsReadByValue(string mutation, bool accepted)
    {
        foreach (var (name, count, subtype) in new[]
        {
            ("Arena of Glory", 1, CardSubtype.Mountain),
            ("Gingerbread Cabin", 3, CardSubtype.Forest),
        })
        {
            using var game = new TestGame();
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var expected = new PermanentsControlled(CountedControl.You, count, ObjectFilter.Is(subtype));
            var mutated = mutation switch
            {
                "one fewer" => expected with { Count = count - 1 },
                "one more" => expected with { Count = count + 1 },
                "wrong subtype" => expected with { Filter = ObjectFilter.Is(CardSubtype.Island) },
                "wrong player" => expected with { Whose = CountedControl.YourOpponents },
                "or fewer" => expected with { AtMost = true },
                _ => expected,
            };

            var replacement = new ConditionalEntersTappedReplacement(card, mutated);
            var problems = ConstructedEntryReplacements.Check(row, card, [replacement], unconditional: false).Problems;
            if (accepted) problems.Should().BeEmpty();
            else problems.Should().Contain(p => p.Contains(name, StringComparison.Ordinal)
                && p.Contains("line 1", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OtherForestsExcludeTheSourceIncludingACopy(bool copy)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
        game.Place(game.Bob, "Forest");
        var cabin = game.Place(copy ? game.Bob : game.Alice, "Gingerbread Cabin");
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[cabin];
        var condition = installed.Select(replacement => replacement.Tag)
            .OfType<ConditionalEntersTappedReplacement>().Single().Condition!;
        var source = cabin;
        if (copy)
        {
            source = game.Place(game.Alice, "Vesuva", ZoneType.Hand);
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueFromPile(cabin);
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(source))).Should().BeTrue();
        }

        // CR 614.12, 707.2. Ask the installed condition with a qualifying source
        // in the set being scanned so that counting the source crosses the boundary.
        source.Zone.Should().Be(ZoneType.Battlefield);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Forest).Should().BeTrue();
        condition.Holds(game.Alice, source).Should().BeFalse("there are two other Forests");
        game.Place(game.Alice, "Forest");
        condition.Holds(game.Alice, source).Should().BeTrue("there are three other Forests");
        game.Place(game.Alice, "Forest");
        condition.Holds(game.Alice, source).Should().BeTrue("the condition is three or more");
    }

    [Theory]
    [InlineData("omitted")]
    [InlineData("installed twice")]
    [InlineData("one less")]
    [InlineData("one more")]
    [InlineData("or fewer")]
    [InlineData("any land")]
    [InlineData("another condition")]
    public void ABrokenBasicLandCount_NamesTheCardAndTheLine(string mutation)
    {
        const string name = "Vernal Fen";
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[card].ToList();
        ConstructedEntryReplacements.Check(row, card, installed, unconditional: true).Should().BeEquivalentTo(
            (new List<string>(), 1));

        var basic = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);
        IReplacementEffect<ZoneMoveIntent> Counting(int count, ObjectFilter? filter = null, bool atMost = false) =>
            On(card, 0, new ConditionalEntersTappedReplacement(card,
                new PermanentsControlled(CountedControl.You, count, filter ?? basic, atMost)));

        List<IReplacementEffect<ZoneMoveIntent>> broken = mutation switch
        {
            "omitted" => [],
            "installed twice" => [.. installed, Counting(2)],
            "one less" => [Counting(1)],
            "one more" => [Counting(3)],
            "or fewer" => [Counting(2, atMost: true)],
            "any land" => [Counting(2, ObjectFilter.Is(CardType.Land))],
            _ => [On(card, 0, Condition(card, 2))],
        };

        ConstructedEntryReplacements.Check(row, card, broken, unconditional: true).Problems.Should()
            .Contain(p => p.Contains(name, StringComparison.Ordinal) && p.Contains("line 1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Bountiful Promenade", "omitted")]
    [InlineData("Bountiful Promenade", "one less")]
    [InlineData("Bountiful Promenade", "one more")]
    [InlineData("Bountiful Promenade", "their lands")]
    [InlineData("Turbulent Fen", "omitted")]
    [InlineData("Turbulent Fen", "one less")]
    [InlineData("Turbulent Fen", "one more")]
    [InlineData("Turbulent Fen", "or fewer")]
    [InlineData("Turbulent Fen", "your lands")]
    [InlineData("Turbulent Fen", "any permanent")]
    [InlineData("Turbulent Fen", "opponents")]
    public void ABrokenOpponentCondition_NamesTheCardAndTheLine(string name, string mutation)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[card].ToList();
        ConstructedEntryReplacements.Check(row, card, installed, unconditional: true).Should().BeEquivalentTo(
            (new List<string>(), 1));
        var number = name == "Turbulent Fen" ? 8 : 2;
        var lands = ObjectFilter.Is(CardType.Land);
        EntersUntappedCondition? wrong = (name, mutation) switch
        {
            (_, "omitted") => null,
            ("Turbulent Fen", "one less") => new PermanentsControlled(CountedControl.YourOpponents, number - 1, lands),
            ("Turbulent Fen", "one more") => new PermanentsControlled(CountedControl.YourOpponents, number + 1, lands),
            (_, "one less") => new OpponentsAtLeast(number - 1),
            (_, "one more") => new OpponentsAtLeast(number + 1),
            (_, "their lands") => new PermanentsControlled(CountedControl.YourOpponents, number, lands),
            (_, "or fewer") => new PermanentsControlled(CountedControl.YourOpponents, number, lands, AtMost: true),
            (_, "your lands") => new PermanentsControlled(CountedControl.You, number, lands),
            (_, "any permanent") => new PermanentsControlled(CountedControl.YourOpponents, number, ObjectFilter.Any),
            _ => new OpponentsAtLeast(number),
        };

        ConstructedEntryReplacements.Check(row, card,
                wrong is null ? [] : [On(card, 0, new ConditionalEntersTappedReplacement(card, wrong))], unconditional: true)
            .Problems.Should().Contain(p => p.Contains(name, StringComparison.Ordinal) && p.Contains("line 1", StringComparison.Ordinal));
    }

    /// <summary>A check land's condition is compared by value: the side, the number and the two types in the printed
    /// order.</summary>
    [Theory]
    [InlineData("as printed", true)]
    [InlineData("another type", false)]
    [InlineData("other order", false)]
    [InlineData("one type", false)]
    [InlineData("two of them", false)]
    [InlineData("or fewer", false)]
    [InlineData("opponents", false)]
    public void ACheckLandCondition_IsReadByValue(string mutation, bool accepted)
    {
        const string name = "Clifftop Retreat";
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var mountain = ObjectFilter.Is(CardSubtype.Mountain);
        var plains = ObjectFilter.Is(CardSubtype.Plains);
        PermanentsControlled condition = mutation switch
        {
            "as printed" => new(CountedControl.You, 1, mountain | plains),
            "another type" => new(CountedControl.You, 1, mountain | ObjectFilter.Is(CardSubtype.Forest)),
            "other order" => new(CountedControl.You, 1, plains | mountain),
            "one type" => new(CountedControl.You, 1, mountain),
            "two of them" => new(CountedControl.You, 2, mountain | plains),
            "or fewer" => new(CountedControl.You, 1, mountain | plains, AtMost: true),
            _ => new(CountedControl.YourOpponents, 1, mountain | plains),
        };

        var problems = ConstructedEntryReplacements.Check(row, card,
            [On(card, 0, new ConditionalEntersTappedReplacement(card, condition))], unconditional: true).Problems;

        if (accepted) problems.Should().BeEmpty();
        else problems.Should().Contain(p => p.Contains(name, StringComparison.Ordinal) && p.Contains("line 1", StringComparison.Ordinal));
    }

    /// <summary>A fast or slow land's condition is compared by value: the side, the number, the direction and any land,
    /// each as printed.</summary>
    [Theory]
    [InlineData("as printed", true)]
    [InlineData("one less", false)]
    [InlineData("one more", false)]
    [InlineData("other direction", false)]
    [InlineData("opponents", false)]
    [InlineData("basic only", false)]
    [InlineData("another condition", false)]
    public void AnOtherLandsCondition_IsReadByValue(string mutation, bool accepted)
    {
        foreach (var (name, atMost) in new[] { ("Blackcleave Cliffs", true), ("Haunted Ridge", false) })
        {
            using var game = new TestGame();
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var printed = new PermanentsControlled(CountedControl.You, 2, ObjectFilter.Is(CardType.Land), atMost);
            EntersUntappedCondition condition = mutation switch
            {
                "as printed" => printed,
                "one less" => printed with { Count = 1 },
                "one more" => printed with { Count = 3 },
                "other direction" => printed with { AtMost = !atMost },
                "opponents" => printed with { Whose = CountedControl.YourOpponents },
                "basic only" => printed with { Filter = printed.Filter & ObjectFilter.Is(CardSupertype.Basic) },
                _ => new OpponentsAtLeast(2),
            };

            var problems = ConstructedEntryReplacements.Check(row, card,
                [On(card, 0, new ConditionalEntersTappedReplacement(card, condition))], unconditional: true).Problems;

            if (accepted) problems.Should().BeEmpty();
            else problems.Should().Contain(p => p.Contains(name, StringComparison.Ordinal) && p.Contains("line 1", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("omitted")]
    [InlineData("installed twice")]
    [InlineData("another type")]
    [InlineData("one type")]
    [InlineData("an exception")]
    [InlineData("no reveal")]
    public void ABrokenReveal_NamesTheCardAndTheLine(string mutation)
    {
        const string name = "Game Trail";
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[card].ToList();
        ConstructedEntryReplacements.Check(row, card, installed, unconditional: true).Should().BeEquivalentTo(
            (new List<string>(), 1));

        IReplacementEffect<ZoneMoveIntent> Revealing(EntersUntappedCondition? orElse, params CardSubtype[] types) =>
            On(card, 0, RevealCardFromHandReplacement.OrEntersTapped(card, types, "a card", orElse));

        List<IReplacementEffect<ZoneMoveIntent>> broken = mutation switch
        {
            "omitted" => [],
            "installed twice" => [.. installed, Revealing(null, CardSubtype.Mountain, CardSubtype.Forest)],
            "another type" => [Revealing(null, CardSubtype.Mountain, CardSubtype.Island)],
            "one type" => [Revealing(null, CardSubtype.Mountain)],
            "an exception" => [Revealing(new APlayerHasLifeAtMost(13), CardSubtype.Mountain, CardSubtype.Forest)],
            _ => [On(card, 0, new EntersTappedReplacement(card))],
        };

        ConstructedEntryReplacements.Check(row, card, broken, unconditional: true).Problems.Should()
            .Contain(p => p.Contains(name, StringComparison.Ordinal) && p.Contains("line 1", StringComparison.Ordinal));
    }

    private static ConditionalEntersTappedReplacement Condition(Card card, int life) => new(card, new APlayerHasLifeAtMost(life));

    private static IReplacementEffect<ZoneMoveIntent> On(Card card, int face, IReplacementEffect<ZoneMoveIntent> effect) =>
        new FaceReplacement<ZoneMoveIntent>(card, face, effect);

    private static List<string> Check(
        Func<Card, Card, List<IReplacementEffect<ZoneMoveIntent>>, List<IReplacementEffect<ZoneMoveIntent>>> mutate)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Name, ZoneType.Hand);
        var installed = ConstructedEntryReplacements.Index(game.Services.Replacements)[card].ToList();
        var (problems, compared) = ConstructedEntryReplacements.Check(Row, card,
            mutate(card, game.Place(game.Bob, Name, ZoneType.Hand), installed), unconditional: true);
        compared.Should().Be(1);
        return problems;
    }
}
