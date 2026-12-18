using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5890 — CR 116.2a, 305.1, 601.1: "you may play" a card lets its player cast it when it is a spell and play it
/// when it is a land, and "you may cast" lets them cast it. Both are the one grant,
/// <c>ExilePlayPermission.Grant</c> (with <c>GrantUntil</c> for its duration, one value of
/// <c>ExilePlayExpiry</c> for each printed duration): a spell-cast grant alone makes a land that was exiled this
/// way unplayable, and a step counted by a card is a second clock.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ExilePlayGrantGuardTests
{
    /// <summary>Only the cast half of the permission: the grant a "cast" line makes and the one a "play" line must
    /// not.</summary>
    private static readonly Regex CastHalf = new(@"\.GrantRuntimeExileCast\(");

    /// <summary>A printed line that lets its player play a card that was exiled.</summary>
    private static readonly Regex PlayLine = new(@"\bexile[^\n]*\b(may|can) play\b|\b(may|can) play\b[^\n]*\bexile",
        RegexOptions.IgnoreCase);

    private static readonly Regex CardNames = new(@"\[CardName\(""([^""]+)""\)\]");

    private static readonly string[] TheGrantItself =
        ["Majik.Core/Cards/Card.cs", "Majik.Core/Keywords/ExilePlayPermission.cs"];

    /// <summary>The cards a source file builds that print a "play" line, when it grants the cast half alone. A file
    /// that names no card cannot be told from one that does not: it is listed too.</summary>
    internal static IReadOnlyList<string> CastOnlyForAPlayLine(string source, Func<string, string> printedText)
    {
        if (!CastHalf.IsMatch(source)) return [];
        var names = CardNames.Matches(source).Select(m => m.Groups[1].Value).ToList();
        if (names.Count == 0) return ["(names no card)"];
        return names.Where(name => PlayLine.IsMatch(printedText(name))).ToList();
    }

    [Fact]
    public void NoFactoryOrTemplate_GrantsTheCastHalfAlone_ForAPlayLine()
    {
        var root = RepoRoot();
        var repo = EmbeddedCardRepository.Shared;
        string Printed(string name) => PrintedText(repo.GetByName(name)
            ?? throw new InvalidOperationException($"{name} is not in the card pool"));

        var found = new List<string>();
        foreach (var (file, source) in SourceFiles(root))
        {
            if (TheGrantItself.Contains(file)) continue;
            foreach (var card in CastOnlyForAPlayLine(source, Printed)) found.Add($"{file}: {card}");
        }

        found.Should().BeEmpty(
            "a \"you may play\" line grants both halves through ExilePlayPermission.Grant: a land is played, not cast "
            + "(CR 305.1, 601.1)");
    }

    [Theory]
    [InlineData("When this creature enters, exile the top card of your library. Until end of turn, you may play that card.", true)]
    [InlineData("Whenever you discard one or more cards, exile the top card of your library. You may play that card until your next end step.", true)]
    [InlineData("Exile the top card of your library. Until end of turn, you may cast that card.", false)]
    [InlineData("Exile the top card of your library face down. Until end of turn, you may cast it.", false)]
    public void AGrantOfTheCastHalfAlone_IsFound_ForAPlayLineOnly(string printed, bool found)
    {
        const string source = "[CardName(\"Some Card\")]\nclass F { void R(Card c) { c.GrantRuntimeExileCast(you, price); } }";

        CastOnlyForAPlayLine(source, _ => printed).Count.Should().Be(found ? 1 : 0);
        CastOnlyForAPlayLine("class Binder { void R(Card c) { c.GrantRuntimeExileCast(you, price); } }", _ => printed)
            .Should().Equal("(names no card)");
        CastOnlyForAPlayLine("[CardName(\"Some Card\")]\nclass F { void R(Card c) { ExilePlayPermission.Grant(c, you, price); } }",
            _ => printed).Should().BeEmpty("the one path grants both halves");
    }

    [Fact]
    public void OnlyTheOnePath_GrantsTheLandHalf() =>
        Uses(@"\.GrantRuntimeExileLandPlay\(")
            .Should().Equal("Majik.Core/Keywords/ExilePlayPermission.cs");

    /// <summary>A grant ends by the action <c>Grant</c> returned: it takes both halves, and only from the object and
    /// the player it was given to. A card that clears one half by hand leaves a land playable for good (Light Up the
    /// Stage, Reckless Impulse), or ends a later permission on the same card (CR 400.7, 514.2).</summary>
    [Fact]
    public void NoCard_ClearsAPlayPermissionByHand() =>
        SourceFiles(RepoRoot())
            .Where(f => !TheGrantItself.Contains(f.File))
            .Where(f => Regex.IsMatch(f.Source, @"ExilePlayPermission\.Grant(Until)?\("))
            .Where(f => Regex.IsMatch(f.Source, @"\.ClearRuntimeExile(Cast|LandPlay)\b"))
            .Select(f => f.File)
            .Should().BeEmpty("the permission ends through the action Grant returned");

    /// <summary>"Until end of turn", "until the end of your next turn" and "until your next end step" are the three
    /// values of <c>ExilePlayExpiry</c>, counted by the permission's one scheduler: a card that subscribes to the
    /// steps for its own exile-play permission has a clock that disagrees with it (CR 513.1, 514.2).</summary>
    [Fact]
    public void NoCard_CountsStepsForAnExilePlayPermission() =>
        SourceFiles(RepoRoot())
            .Where(f => f.File.StartsWith("Majik.Core/") && f.File != "Majik.Core/Keywords/ExilePlayPermission.cs")
            .Where(f => Regex.IsMatch(f.Source, @"ExilePlayPermission\.|ExilePlayExpiry\."))
            .Where(f => Regex.IsMatch(f.Source, @"Action<StepStartedEvent>|Subscribe<StepStartedEvent>"))
            .Select(f => f.File)
            .Should().BeEmpty("the duration is an ExilePlayExpiry, counted in one place");

    private static string PrintedText(CardEntity card) => string.Join('\n',
        new[] { card.OracleText }.Concat(card.Faces.Select(face => face.OracleText)).Where(t => !string.IsNullOrEmpty(t)));

    private static IEnumerable<(string File, string Source)> SourceFiles(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, "Majik.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(path => (File: Path.GetRelativePath(root, path).Replace('\\', '/'), Source: CodeOnly(File.ReadAllText(path))))
            .OrderBy(f => f.File, StringComparer.Ordinal);

    /// <summary>The source without its comments, which cite the calls they describe.</summary>
    private static string CodeOnly(string source) =>
        string.Join('\n', source.Split('\n').Where(line => !line.TrimStart().StartsWith("//")));

    private static IReadOnlyList<string> Uses(string pattern)
    {
        var uses = new Regex(pattern);
        return SourceFiles(RepoRoot()).Where(f => uses.IsMatch(f.Source)).Select(f => f.File)
            .Where(file => !file.EndsWith("/Cards/Card.cs")).ToList();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test output");
    }
}
