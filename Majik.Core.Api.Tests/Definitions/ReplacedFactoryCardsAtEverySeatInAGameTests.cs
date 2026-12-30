using System.Reflection;
using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// Every printed line of every card whose hand-written factory <c>replace-factories</c> replaced, played on the card
/// itself at two and at four seats (CR 806), in its family's games or its own per-card games.
/// The cards are the rows of <c>replaced-factory-cards.txt</c> and of every file in
/// <c>replaced-factory-cards/</c>, which the command writes: nothing here names one.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ReplacedFactoryCardsAtEverySeatInAGameTests
{
    private const string List = "Majik.Core.Api.Tests/Definitions/replaced-factory-cards.txt";
    private const string Folder = "Majik.Core.Api.Tests/Definitions/replaced-factory-cards";

    private static readonly Lazy<IReadOnlyList<string>> Cards = new(() => Listed(Ratchet.Working));

    private static IReadOnlyList<string> Listed(Ratchet.ITree tree) =>
        [.. tree.Files(Folder).Prepend(List)
            .SelectMany(path => Ratchet.Rows(tree.Read(path) ?? throw new FileNotFoundException(path)))
            .Select(row => row[0])];

    public static TheoryData<string, int> FamiliesAndSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var family in FamilyRegistry.LineFamilies.Where(f => Cards.Value.Any(card => f.LinesOf(card).Count > 0)))
        {
            data.Add(family.Name, 2);
            data.Add(family.Name, 4);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(FamiliesAndSeats))]
    // Some families' games declare what the rules refuse: any other contained fault fails below.
    [ExpectsContainedFault]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryPrintedLineDoesWhatItSays(string family, int seats)
    {
        var cards = CardFilter.Current.Of(Cards.Value, card => card)
            .Where(card => FamilyRegistry.LineFamily(family).LinesOf(card).Count > 0).ToArray();
        if (cards.Length == 0) return;
        var games = FamilyLines.Sources.Single(type => FamilyLines.DeclaredFamilies(type).Contains(family));
        var theories = games.GetMethods().Where(m => m.IsDefined(typeof(TheoryAttribute))).ToList();
        // The class's data-driven theories are its game of every card; a card they have no row for is played by the
        // rows written for it, and in a class whose rows are readings by the per-card game.
        var generated = Rows<MemberDataAttribute>(theories);
        var written = Rows<InlineDataAttribute>(theories);
        var perCard = games.GetMethod("Plays", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
            [typeof(string), typeof(Variant)]);

        var failed = new List<string>();
        using var table = Table.SeatAtLeast(seats);
        using var minimum = TestGame.AtLeastSeats(seats);
        foreach (var card in cards)
        {
            var rows = generated[card].ToList();
            if (rows.Count == 0 && perCard is not null) rows.Add((perCard, [card, Variant.Plain]));
            if (rows.Count == 0) rows = written[card].ToList();
            // A class whose theories take their cards from its own selection plays any other card by its line game.
            if (rows.Count == 0 && games.GetProperty("LineGame")?.GetValue(null) is IPlaysLine lineGame && lineGame.CanPlay(card))
                rows.Add((((Func<IPlaysLine, string, string, Task>)Play).Method, [lineGame, card, family]));
            if (rows.Count == 0) failed.Add($"{card}: {games.Name} has no game of it");
            foreach (var (method, row) in rows)
            {
                var built = 0;
                try
                {
                    using (ConstructionAudit.Begin(made => built += IsThe(card, made) ? 1 : 0))
                        await Run(games, method, row);
                    if (built == 0) failed.Add($"{card}: {method.Name} built no such card");
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    failed.Add($"{card}: {method.Name}: {e.Message}");
                }
            }
        }

        failed.Should().BeEmpty($"each line of family {family} works at {seats} seats");
    }

    private static Task Play(IPlaysLine game, string card, string family) =>
        game.Play(card, [.. FamilyRegistry.LineFamily(family).LinesOf(card)]);

    // Each theory row that names a card first, under that card.
    private static ILookup<string, (MethodInfo Method, object[] Row)> Rows<TData>(IEnumerable<MethodInfo> theories)
        where TData : DataAttribute =>
        theories.SelectMany(method => method.GetCustomAttributes<TData>().SelectMany(data => data.GetData(method))
                .Select(row => (Method: method, Row: row)))
            .Where(theory => theory.Row is [string, ..])
            .ToLookup(theory => (string)theory.Row[0], StringComparer.Ordinal);

    private static bool HasWrittenClassSections(string card) =>
        EmbeddedCardRepository.Shared.GetByName(card)?.Layout == "class"
        && NamedCardFactory.DeclaredDefinitionOf(card)?.Faces[0].Abilities.OfType<Majik.Core.Definitions.ClassLevelDef>().Any() == true;

    // Class definitions own their ordered sections as a unit (CR 717.2a). Play their attributed section games
    // at the same seat counts as the family games. A skipped game or a game with no fixture row cannot cover a line.
    private static readonly Lazy<ILookup<string, (int Line, MethodInfo Method)>> ClassSectionGames = new(() =>
        typeof(ReplacedFactoryCardsAtEverySeatInAGameTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<FactAttribute>() is { Skip: null } && method.GetParameters().Length == 0)
            .SelectMany(method => method.GetCustomAttributes<ValidatesAttribute>()
                .Where(proof => proof.Line > 0 && HasWrittenClassSections(proof.Card))
                .Select(proof => (proof.Card, proof.Line, Method: method)))
            .ToLookup(proof => proof.Card, proof => (proof.Line, proof.Method), StringComparer.Ordinal));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryWrittenClassSectionIsPlayed(int seats)
    {
        using var table = Table.SeatAtLeast(seats);
        using var minimum = TestGame.AtLeastSeats(seats);
        foreach (var card in CardFilter.Current.Of(Cards.Value, name => name).Where(HasWrittenClassSections))
        foreach (var method in ClassSectionGames.Value[card].Select(proof => proof.Method).Distinct())
        {
            var built = 0;
            using (ConstructionAudit.Begin(made => built += IsThe(card, made) ? 1 : 0))
                await Run(method.DeclaringType!, method, []);
            built.Should().BePositive($"{method.Name} plays {card}");
        }
    }

    /// <summary>A row the command wrote names a card built from a definition. Every rule in it has a game.</summary>
    [Fact]
    public void EveryListedCard_IsBuiltFromADefinition_AndEveryPrintedLineOfItIsPlayed()
    {
        Cards.Value.Should().OnlyHaveUniqueItems().And.NotBeEmpty();
        Cards.Value.Where(card => NamedCardFactory.DeclaredDefinitionOf(card) is null)
            .Should().BeEmpty("a replaced card is built from its definition");
        var proofs = DeckValidation.DeckValidation.Proofs();
        Cards.Value.SelectMany(card => DeckValidation.DeckValidation.Lines(card)
                .Where(line => line.Line > 0
                    && !FamilyRegistry.LineFamilies.Any(f => f.LinesOf(card).Any(found => found.Line == line.Line))
                    && !ClassSectionGames.Value[card].Any(game => game.Line == line.Line)
                    && !proofs[(card, line.Line)].Any(proof => !proof.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)))
                .Select(line => $"{card}, line {line.Line}"))
            .Should().BeEmpty("each printed line has a family game, an attributed Class section game or a per-card game");
    }

    /// <summary>Nothing else records which cards were replaced, so a row lost from a list would end that card's games
    /// unseen. A card main lists leaves only with its definition.</summary>
    [Fact]
    public void NoCardMainLists_LeavesWhileItIsBuiltFromADefinition()
    {
        Ratchet.Working.Files(Folder).Where(path => !Ratchet.Rows(Ratchet.Working.Read(path)).Any())
            .Should().BeEmpty("a file of the folder names the cards of a run");
        if (Ratchet.Base is not { } main) return;
        Listed(main).Except(Cards.Value).Where(card => NamedCardFactory.DeclaredDefinitionOf(card) is not null)
            .Should().BeEmpty("a replaced card stays listed, so that it stays played");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheTableTheseGamesAreSeatedAtHasThatManySeats(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();

        game.Players.Should().HaveCount(seats);
    }

    private static bool IsThe(string card, ICard made) =>
        made.Name == card || card.StartsWith(made.Name + " //", StringComparison.Ordinal);

    private static async Task Run(Type games, MethodInfo method, object[] row)
    {
        var constructor = games.GetConstructors().Single();
        var instance = method.IsStatic ? null
            : constructor.Invoke(constructor.GetParameters().Length == 0 ? null : [new Quiet()]);
        // The game is judged by its own rules on contained faults, as when xUnit runs it.
        var faults = new FailOnUnexpectedContainedFaultAttribute();
        faults.Before(method);
        try
        {
            if (method.Invoke(instance, row) is Task task) await task;
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            throw inner;
        }
        finally
        {
            (instance as IDisposable)?.Dispose();
        }
        faults.After(method);
    }

    private sealed class Quiet : ITestOutputHelper
    {
        public void WriteLine(string message) { }
        public void WriteLine(string format, params object[] args) { }
    }
}
