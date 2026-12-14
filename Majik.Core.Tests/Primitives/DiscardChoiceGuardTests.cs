using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Primitives;

/// <summary>
/// #4970 — CR 701.9a: a player who discards a card chooses it, unless the effect
/// says otherwise (at random, CR 701.9b). The engine once had a
/// <c>Fx.Discard(player, n)</c> that took the first cards of the hand and asked
/// nobody, at twenty-one call sites. This guard keeps that out:
/// <list type="number">
/// <item><c>Fx</c> has no member that discards cards it picks itself;</item>
/// <item>every call of <c>Fx.DiscardCard</c> (the move of one discard, which
/// takes the card it is given) is given a card that was asked for: the card is a
/// parameter of the method (its caller chose it), or the method asks a seat
/// (<c>IDecisions.Ask</c>, <c>DiscardChoice</c>, <c>EachPlayer</c>, an agent's
/// choice), or it is in <see cref="Known"/> with the rule that makes it right.</item>
/// <item>(#5654) no code puts a hand card into a graveyard by hand: such a card is
/// not counted as discarded, and nothing that triggers on a discard sees it. The
/// sites left only fall (they are compared with main).</item>
/// </list>
/// </summary>
[Trait("Category", "Guard")]
public sealed class DiscardChoiceGuardTests(ITestOutputHelper output)
{
    /// <summary>Where a method gets its card from a seat.</summary>
    private static readonly Regex Asks = new(
        @"\bAsk\w*\(|\bChoose\w*\(|DiscardChoice\.|EachPlayer\.|\bDecision\b|ChooseOne<|ChooseSome<|\b(May)?FromHandAsync\(|PlayerDecisions\.",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Calls that give a card they did not ask for, per file: how many, and the
    /// rule. Shrink-only.
    /// </summary>
    private static readonly Dictionary<string, (int Sites, string Reason)> Known = new()
    {
        ["DiscardChoice.cs"] = (1, "carries out what the players chose, or what the random numbers picked (CR 701.9a, 701.9b)"),
        ["EachPlayer.cs"] = (1, "carries out what each player chose through DiscardDecision (CR 101.4, 701.9a)"),
        ["DiscardACardCost.cs"] = (1, "the card is the player's choice at the cost prompt (CR 601.2b, 601.2h, ChosenDiscard.Resolve)"),
        ["DiscardFilteredCost.cs"] = (1, "the cards are the player's choices through ObjectCostSelection (CR 601.2h)"),
        ["DiscardCardsAdditionalCost.cs"] = (1, "the cards are the player's choice at the cost prompt (CR 601.2b, 601.2h, ChosenCards.Resolve)"),
        ["DiscardCardsCost.cs"] = (1, "the cards are the player's choice at the cost prompt (CR 601.2b, 601.2h, ChosenCards.Resolve)"),
        ["DiscardSelfCost.cs"] = (1, "\"discard this card\": the card is named by the cost itself (CR 702.29a, 601.2h)"),
        ["IChooseCardToDiscardCost.cs"] = (1, "the card is the player's choice at the cost prompt (CR 601.2b, 601.2h)"),
        ["PitchAndDiscardAlternativeCost.cs"] = (1, "the cards are the player's choice when the alternative cost is announced (CR 118.9, 601.2b, 601.2h)"),
        ["PrintedAlternativeCost.cs"] = (1, "the cards are the player's choice when the alternative cost is announced (CR 118.9, 601.2b, 601.2h)"),
    };

    internal sealed record Site(string File, int Line, string Text)
    {
        public override string ToString() => $"{File}:{Line}: {Text}";
    }

    /// <summary>The calls of <c>DiscardCard</c> in <paramref name="source"/> that are given a card nobody was asked for.</summary>
    internal static IEnumerable<Site> Scan(string source, string file)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = call.Expression switch
            {
                MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                IdentifierNameSyntax i => i.Identifier.Text,
                _ => null,
            };
            if (name != "DiscardCard" || call.ArgumentList.Arguments.Count < 2) continue;

            var card = call.ArgumentList.Arguments[1].Expression;
            var member = call.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault(static m => m is not TypeDeclarationSyntax);
            if (member is null) continue;
            var text = member.ToString();
            var parameters = call.Ancestors()
                .SelectMany(static a => a switch
                {
                    BaseMethodDeclarationSyntax method => method.ParameterList.Parameters.Select(static p => p.Identifier.Text),
                    LocalFunctionStatementSyntax local => local.ParameterList.Parameters.Select(static p => p.Identifier.Text),
                    ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Select(static p => p.Identifier.Text),
                    SimpleLambdaExpressionSyntax lambda => [lambda.Parameter.Identifier.Text],
                    _ => Enumerable.Empty<string>(),
                })
                .ToHashSet();

            var givenByTheCaller = card is IdentifierNameSyntax id && parameters.Contains(id.Identifier.Text);
            if (givenByTheCaller || Asks.IsMatch(text)) continue;
            yield return new Site(file, call.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                Regex.Replace(call.ToString(), @"\s+", " "));
        }
    }

    [Fact]
    public void Fx_HasNoDiscardThatPicksTheCardsItself()
    {
        var picking = typeof(Fx)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static m => m.Name.StartsWith("Discard", StringComparison.Ordinal) && m.Name != nameof(Fx.DiscardCard))
            .Select(static m => m.ToString())
            .ToList();

        picking.Should().BeEmpty(
            "a discard asks the discarding player which card (CR 701.9a): use DiscardChoice, "
            + "which asks a seat of the game (or picks at random, CR 701.9b, when the card says so)");
    }

    [Fact]
    public void EveryCallOfDiscardCard_IsGivenACardThatWasAskedFor()
    {
        var found = new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot" }
            .Select(project => Path.Combine(Majik.Core.Tests.Services.ApnapOrderGuardTests.RepoRoot(), project))
            .Where(Directory.Exists)
            .SelectMany(static project => Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(f => Scan(File.ReadAllText(f), Path.GetFileName(f)))
            .GroupBy(static s => s.File)
            .ToDictionary(static g => g.Key, static g => g.ToList());
        output.WriteLine($"{found.Sum(static f => f.Value.Count)} unasked calls in {found.Count} files; {Known.Count} known");

        var problems = new List<string>();
        foreach (var (file, sites) in found)
        {
            var allowed = Known.TryGetValue(file, out var known) ? known.Sites : 0;
            if (sites.Count > allowed) problems.Add($"{file}: {sites.Count} (known: {allowed})\n  " + string.Join("\n  ", sites));
        }
        foreach (var (file, known) in Known)
        {
            var now = found.TryGetValue(file, out var sites) ? sites.Count : 0;
            if (now < known.Sites) problems.Add($"{file}: fell from {known.Sites} to {now}: lower or remove its Known entry (shrink-only)");
        }
        foreach (var problem in problems) output.WriteLine(problem);

        problems.Should().BeEmpty(
            "the player who discards chooses the card (CR 701.9a): ask them with DiscardChoice (a random discard says so: CR 701.9b)");
    }

    [Fact]
    public void EveryKnownCall_SaysWhichRuleMakesItRight()
    {
        Known.Where(static k => !k.Value.Reason.Contains("CR ", StringComparison.Ordinal)).Select(static k => k.Key)
            .Should().BeEmpty("a card the player did not choose is right only by a rule: cite it");
    }

    /// <summary>The places in <paramref name="source"/> that take a card from a hand to a graveyard without
    /// <c>Fx.DiscardCard</c>: a hand removal paired with a graveyard add, a move from the hand to the
    /// graveyard, or a batch move to the graveyard in a member that reads a hand.</summary>
    internal static IEnumerable<Site> Bypasses(string source, string file)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>().Where(static m => m is not (TypeDeclarationSyntax or BaseNamespaceDeclarationSyntax)))
        {
            var calls = member.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(static c => (Call: c, Text: Regex.Replace(c.Expression.ToString(), @"\s+", ""),
                    Arguments: c.ArgumentList.Arguments.Select(static a => Regex.Replace(a.Expression.ToString(), @"\s+", "")).ToList()))
                .ToList();
            var fromHand = calls.Where(static c => c.Text.EndsWith("Hand.RemoveCard", StringComparison.Ordinal) && c.Arguments.Count == 1)
                .Select(static c => c.Arguments[0]).ToHashSet();
            var readsAHand = member.ToString().Contains("Zones.Hand", StringComparison.Ordinal);
            foreach (var (call, text, arguments) in calls)
            {
                var toGraveyard = arguments.Any(static a => a.EndsWith("ZoneType.Graveyard", StringComparison.Ordinal));
                var bypass = text.EndsWith("Graveyard.AddCard", StringComparison.Ordinal)
                        ? arguments.Count == 1 && fromHand.Contains(arguments[0])
                    : text.EndsWith("MoveNonbattlefieldCards", StringComparison.Ordinal)
                        ? toGraveyard && readsAHand
                    // MoveCard(card, from, to): from the hand, not back to it.
                    : toGraveyard && text.EndsWith("MoveCard", StringComparison.Ordinal)
                        && arguments.FindIndex(static a => a.EndsWith("ZoneType.Hand", StringComparison.Ordinal)) is >= 0 and var from
                        && from < arguments.FindIndex(static a => a.EndsWith("ZoneType.Graveyard", StringComparison.Ordinal));
                if (bypass)
                    yield return new Site(file, call.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        Regex.Replace(call.ToString(), @"\s+", " "));
            }
        }
    }

    private static IReadOnlyDictionary<string, int> BypassesIn(Ratchet.ITree tree) =>
        tree.FilesContaining("Majik.Core", ".cs", "Graveyard")
            .Where(static f => !f.Contains("/obj/", StringComparison.Ordinal) && !f.Contains("/bin/", StringComparison.Ordinal)
                && !f.EndsWith("/Primitives/Fx.cs", StringComparison.Ordinal))
            .Select(f => (File: f, Count: Bypasses(tree.Read(f)!, f).Count()))
            .Where(static f => f.Count > 0)
            .ToDictionary(static f => f.File, static f => f.Count);

    [Fact]
    public void NoMoreHandCardsReachAGraveyardOutsideTheDiscardFunnel()
    {
        foreach (var (file, count) in BypassesIn(Ratchet.Working).OrderBy(static f => f.Key, StringComparer.Ordinal))
            output.WriteLine($"{count} {file}");

        Ratchet.Rises("hand-to-graveyard", BypassesIn).Should().BeEmpty(
            "a card a player discards goes through Fx.DiscardCard (DiscardChoice asks which, or takes a whole hand), "
            + "which counts it and tells what triggers on a discard (CR 701.9a)");
    }

    [Theory]
    [InlineData("var c = me.Zones.Hand.GetCards().First(); me.Zones.Hand.RemoveCard(c); me.Zones.Graveyard.AddCard(c);")]
    [InlineData("zones.MoveCard(given, ZoneType.Hand, ZoneType.Graveyard, me);")]
    [InlineData("ZoneService.MoveNonbattlefieldCards(me.Zones.Hand.GetCards(), ZoneType.Graveyard);")]
    public void TheScan_FlagsAHandCardPutIntoAGraveyard(string body) =>
        Bypasses(InAMethod(body), "Sample.cs").Should().ContainSingle();

    [Theory]
    [InlineData("Fx.DiscardCard(me, given, wasCost: false);")]
    [InlineData("me.Zones.Hand.RemoveCard(given); me.Zones.Exile.AddCard(given);")]
    [InlineData("zones.MoveCard(given, ZoneType.Stack, ZoneType.Graveyard, me);")]
    [InlineData("zones.MoveCard(given, ZoneType.Graveyard, ZoneType.Hand, me);")]
    [InlineData("ZoneService.MoveNonbattlefieldCards(milled, ZoneType.Graveyard);")]
    public void TheScan_PassesOtherMoves(string body) =>
        Bypasses(InAMethod(body), "Sample.cs").Should().BeEmpty();

    // ── The scan sees what it must ──────────────────────────────────────

    private static string InAMethod(string body) =>
        "class C { void M(Player me, ICard given) {\n" + body + "\n} }";

    [Theory]
    [InlineData("var pick = me.Zones.Hand.GetCards().First(); Fx.DiscardCard(me, pick, wasCost: false);")]
    [InlineData("foreach (var c in me.Zones.Hand.GetCards().Take(2).ToList()) Fx.DiscardCard(me, c, wasCost: false);")]
    [InlineData("Fx.DiscardCard(me, me.Zones.Hand.GetCards().Last(), false);")]
    public void TheScan_FlagsADiscardOfACardNobodyWasAskedFor(string body) =>
        Scan(InAMethod(body), "Sample.cs").Should().ContainSingle();

    [Theory]
    [InlineData("Fx.DiscardCard(me, given, wasCost: false);")]
    [InlineData("var pick = await decisions.Ask(new ChooseOne<ICard>(me, ctx, hand)); Fx.DiscardCard(me, pick!, false);")]
    [InlineData("var pick = await DiscardChoice.DiscardAsync(rc, me, 1); Fx.DiscardCard(me, pick[0], false);")]
    public void TheScan_PassesADiscardOfAskedOrGivenCard(string body) =>
        Scan(InAMethod(body), "Sample.cs").Should().BeEmpty();
}
