using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Majik.Bot.Decks.Commander;
using Majik.Bot.Probes;
using Majik.Bot.Tests.Invariants;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.FullGameGate;

[Collection(HandlerHookCollection.Name)]
public sealed class CommanderAcceptanceEvidenceTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private const string Run = "c8d1a5e08faa4d0fb965fb59761542d9";
    private const string PrivateText = "Private fixture and exception detail.";
    private static readonly XNamespace Ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private static readonly string[] StockNames = ["Animated Army", "Reign of Dragons", "Temur Roar", "Tramplesaurus Rex"];

    [Fact]
    public void TheMatrixRequiresExactDeckOrderAndBothSeeds()
    {
        var cases = CommanderAcceptanceEvidence.Cases(Fixture().Stock).ToArray();
        Assert.Equal(9, cases.Length);
        Assert.Equal(9, cases.Select(game => game.TestName).Distinct().Count());
        for (var i = 0; i < StockNames.Length; i++)
        {
            Assert.Equal([StockNames[i], "TasigurValue"], cases[2 * i].DeckOrder);
            Assert.Equal([StockNames[i], "TasigurValue", "AureliaAggro", "TasigurValue"], cases[2 * i + 1].DeckOrder);
        }
        Assert.Equal(StockNames, cases[^1].DeckOrder);
        Assert.Equal([0, 1], CommanderAcceptanceEvidence.Seeds);
    }

    [Fact]
    public void CompleteEvidenceAcceptsWinnersAndRealDrawsOnTheLastTurn()
    {
        var fixture = Fixture();
        var report = fixture.Read(Trx(fixture, change: (game, _) => (game.Seed, game.Standing) switch
        {
            (0, [var winner, var runnerUp]) => game with { Standing = [winner, runnerUp with { Left = LeaveReason.Conceded }] },
            (1, [var a, var b, var c, var d]) => game with
            {
                Standing = [a, b, c, d with { Place = 4, Left = LeaveReason.Conceded, LeftOnTurn = 199 }],
            },
            _ => game,
        }));
        Assert.True(report.GamesVerified);
        Assert.Equal(0, report.ExitCode);
        Assert.Equal((9, 18, 9, 9), (report.ExecutedCases, report.ObservedGames, report.Winners, report.RulesDraws));
        Assert.Empty(report.Failures);
        Assert.DoesNotContain(PrivateText, JsonSerializer.Serialize(report));
    }

    [Fact]
    public async Task AnAdmittedControlProducesACompleteObservationFromTheRealRunner()
    {
        CommanderGateDeck Control(string name) => new(name, BotCommanderDeckCatalog.Get(name).List);
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        var table = new[] { Control(CommanderAcceptanceEvidence.Aurelia), Control(CommanderAcceptanceEvidence.Tasigur) };
        var result = await FullGameGateRunner.RunCommanderAsync(table, 0, CommanderAcceptanceEvidence.MaxTurns, HangGuard.Bound);
        var observation = CommanderFullGameGateTests.Observe(Fixture().Identity, result);
        Assert.Equal(table.Select(deck => deck.Name), observation.DeckOrder);
        Assert.NotNull(observation.LastPrompt);
        Assert.Empty(CommanderAcceptanceEvidence.Failures(observation));
    }

    [Fact]
    public void FormatOnlyRefusalProducesNoGameClaims()
    {
        var fixture = Fixture((deck, _, seats) => deck.Name == StockNames[0] && seats == 4
            ? [new(DeckProblemKind.Commander, null, PrivateText)] : []);
        var report = CommanderAcceptanceEvidence.Read(fixture.Stock, fixture.Identity, fixture.Admission);
        Assert.Equal(CommanderAcceptanceOutcome.AdmissionBlocked, report.Outcome);
        Assert.Equal(1, report.ExitCode);
        Assert.False(report.GamesVerified);
        Assert.Equal((0, 0), (report.ExecutedCases, report.ObservedGames));
        var blocked = Assert.Single(report.Admission, row => row.Problems > 0);
        Assert.Equal((1, 0), (blocked.FormatProblems, blocked.RefusedCards));
        Assert.DoesNotContain(PrivateText, JsonSerializer.Serialize(report));
        Assert.Throws<InvalidDataException>(() => fixture.Read(Trx(fixture)));
    }

    [Fact]
    public void AdmissionCannotRepeatARowOrComeFromAnEarlierBuild()
    {
        var fixture = Fixture();
        var admission = fixture.Admission;
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.Admitted(fixture.Stock, fixture.Identity,
            admission with { Decks = [.. admission.Decks.Skip(1), admission.Decks[1]] }));
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.Admitted(fixture.Stock, fixture.Identity,
            admission with { SourceRevision = new string('a', 40) }));
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.Admitted(fixture.Stock, fixture.Identity,
            admission with { Decks = admission.Decks.Select(row => row with { DistinctCards = 3 }).ToArray() }));
    }

    [Fact]
    public void AdmissionCannotUndercountDistinctRefusals()
    {
        var fixture = Fixture((_, _, _) =>
        [
            new(DeckProblemKind.NotImplemented, "Plains", PrivateText),
            new(DeckProblemKind.NotPlayable, "Island", PrivateText),
        ]);
        Assert.Equal(CommanderAcceptanceOutcome.AdmissionBlocked,
            CommanderAcceptanceEvidence.Read(fixture.Stock, fixture.Identity, fixture.Admission).Outcome);

        var rows = fixture.Admission.Decks;
        var undercount = fixture.Admission with { Decks = [rows[0] with { DistinctRefusedCards = 1 }, .. rows.Skip(1)] };
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.Read(fixture.Stock, fixture.Identity, undercount));
    }

    [Theory]
    [InlineData("no cases")]
    [InlineData("skipped case")]
    [InlineData("wrong exit")]
    [InlineData("early return")]
    [InlineData("seventeen games")]
    [InlineData("duplicate seed")]
    [InlineData("wrong seed")]
    [InlineData("wrong order")]
    [InlineData("stale revision")]
    [InlineData("stale manifest")]
    [InlineData("stale run")]
    [InlineData("aborted run")]
    [InlineData("foreign definition")]
    [InlineData("foreign assembly")]
    [InlineData("missing execution entry")]
    [InlineData("foreign execution entry")]
    [InlineData("duplicate test identifier")]
    [InlineData("failed inner result")]
    [InlineData("passing result has an error")]
    [InlineData("error run record")]
    [InlineData("aborted run record")]
    [InlineData("warning outcome count")]
    [InlineData("completed outcome count")]
    [InlineData("completed run has an error")]
    [InlineData("winner out of order")]
    [InlineData("draw seats out of order")]
    [InlineData("decisive departure before last turn")]
    [InlineData("winner with a drawn opponent")]
    [InlineData("draw with mixed departures")]
    [InlineData("draw with simultaneous concessions")]
    [InlineData("safety-net departures without a fault")]
    [InlineData("compound departure reason")]
    [InlineData("duplicate property")]
    public void InvalidEvidenceCannotBecomeACompletedAudit(string failure)
    {
        var fixture = Fixture();
        var document = Trx(fixture, change: (game, first) => !first ? game : failure switch
        {
            "duplicate seed" or "wrong seed" when game.Seed == 0 => game with { Seed = failure == "wrong seed" ? 2 : 1 },
            "wrong order" => game with { DeckOrder = game.DeckOrder.Reverse().ToArray() },
            "stale revision" => game with { Identity = fixture.Identity with { SourceRevision = new string('d', 40) } },
            "stale manifest" => game with { Identity = fixture.Identity with { ManifestSetId = new string('d', 64) } },
            "stale run" => game with { Identity = fixture.Identity with { RunId = new string('d', 32) } },
            "winner out of order" when game.Seed == 0 => game with { Standing = game.Standing.Reverse().ToArray() },
            "draw seats out of order" when game.Seed == 1 => game with { Standing = game.Standing.Reverse().ToArray() },
            "decisive departure before last turn" when game.Seed == 0 => game with
            {
                Standing = [game.Standing[0], game.Standing[1] with { LeftOnTurn = 1 }],
            },
            "winner with a drawn opponent" when game.Seed == 0 => game with
            {
                Standing = [game.Standing[0], game.Standing[1] with { Left = LeaveReason.Draw }],
            },
            "draw with mixed departures" when game.Seed == 1 => game with
            {
                Standing = [game.Standing[0], game.Standing[1] with { Left = LeaveReason.Conceded }],
            },
            "draw with simultaneous concessions" when game.Seed == 1 => game with
            {
                Standing = game.Standing.Select(row => row with { Left = LeaveReason.Conceded }).ToArray(),
            },
            "safety-net departures without a fault" when game.Seed == 1 => game with
            {
                Standing = game.Standing.Select(row => row with { Left = LeaveReason.Draw }).ToArray(),
            },
            _ => game,
        });
        var results = document.Root!.Element(Ns + "Results")!;
        var first = results.Elements().First();
        var output = first.Element(Ns + "Output")!.Element(Ns + "StdOut")!;
        var definitions = document.Root.Element(Ns + "TestDefinitions")!;
        var entries = document.Root.Element(Ns + "TestEntries")!;
        var definition = definitions.Elements().First();
        var entry = entries.Elements().First();
        var summary = document.Root.Element(Ns + "ResultSummary")!;
        switch (failure)
        {
            case "no cases": results.RemoveNodes(); break;
            case "skipped case": first.SetAttributeValue("outcome", "NotExecuted"); break;
            case "early return": output.Value = ""; break;
            case "seventeen games": output.Value = output.Value[..output.Value.LastIndexOf('\n')]; break;
            case "aborted run": summary.Element(Ns + "Counters")!.SetAttributeValue("aborted", 1); break;
            case "foreign definition":
                definition.Element(Ns + "TestMethod")!.SetAttributeValue("name", "AnAdmittedCommanderTableFinishes");
                break;
            case "foreign assembly":
                definition.SetAttributeValue("storage", "C:/tests/Other.Tests.dll");
                definition.Element(Ns + "TestMethod")!.SetAttributeValue("codeBase", "C:/tests/Other.Tests.dll");
                break;
            case "missing execution entry": entry.Remove(); break;
            case "foreign execution entry": entry.SetAttributeValue("executionId", Guid.NewGuid()); break;
            case "duplicate test identifier":
                var existingId = first.Attribute("testId")!.Value;
                var uppercaseId = existingId.ToUpperInvariant();
                Assert.NotEqual(existingId, uppercaseId);
                results.Elements().Skip(1).First().SetAttributeValue("testId", uppercaseId);
                definitions.Elements().Skip(1).First().SetAttributeValue("id", uppercaseId);
                entries.Elements().Skip(1).First().SetAttributeValue("testId", uppercaseId);
                break;
            case "failed inner result":
                first.Add(new XElement(Ns + "InnerResults", new XElement(Ns + "UnitTestResult", new XAttribute("outcome", "Failed"))));
                break;
            case "passing result has an error":
                output.Parent!.Add(new XElement(Ns + "ErrorInfo", new XElement(Ns + "Message", PrivateText)));
                break;
            case "error run record":
            case "aborted run record":
                summary.Element(Ns + "RunInfos")!
                    .Add(new XElement(Ns + "RunInfo", new XAttribute("outcome", failure == "error run record" ? "Error" : "Aborted")));
                break;
            case "warning outcome count":
                summary.Element(Ns + "Counters")!.SetAttributeValue("warning", 1);
                break;
            case "completed outcome count":
                summary.Element(Ns + "Counters")!.SetAttributeValue("completed", 1);
                break;
            case "completed run has an error":
                summary.Add(new XElement(Ns + "Output", new XElement(Ns + "ErrorInfo", new XElement(Ns + "Message", PrivateText))));
                break;
            case "duplicate property": output.Value = output.Value.Replace("\"Seed\":0", "\"Seed\":99,\"Seed\":0", StringComparison.Ordinal); break;
            case "compound departure reason":
                output.Value = output.Value.Replace("\"Lost\"", "\"Lost, Lost\"", StringComparison.Ordinal);
                break;
        }
        var exit = failure == "wrong exit" ? 1 : 0;
        if (failure is "duplicate property" or "compound departure reason") Assert.Throws<JsonException>(() => fixture.Read(document, exit));
        else Assert.Throws<InvalidDataException>(() => fixture.Read(document, exit));
    }

    [Fact]
    public void MissingAndUnsafeTrxCannotEstablishGameEvidence()
    {
        var fixture = Fixture();
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.Read(fixture.Stock, fixture.Identity, fixture.Admission));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<!DOCTYPE TestRun [<!ENTITY x 'private'>]><TestRun>&x;</TestRun>"));
        Assert.Throws<XmlException>(() => CommanderAcceptanceEvidence.Read(fixture.Stock, fixture.Identity, fixture.Admission, stream, 0));
    }

    [Theory]
    [InlineData("turn cap", CommanderGameFailure.TerminalResult)]
    [InlineData("safety net", CommanderGameFailure.SafetyNet)]
    [InlineData("fallback", CommanderGameFailure.Fallback)]
    [InlineData("rejected answer", CommanderGameFailure.RejectedAnswer)]
    [InlineData("duplicate standing", CommanderGameFailure.Standing)]
    [InlineData("bad departure", CommanderGameFailure.TerminalResult)]
    [InlineData("unknown prompt", CommanderGameFailure.Prompt)]
    public void CompletedFaultedGamesProduceSanitizedFailures(string fault, CommanderGameFailure expected)
    {
        var fixture = Fixture();
        var document = Trx(fixture, true, (game, first) => !first || game.Seed != 0 ? game : fault switch
        {
            "turn cap" => game with
            {
                Winner = "draw", Standing = game.Standing.Select(row => row with { Place = 1, Left = null, LeftOnTurn = null }).ToArray(),
            },
            "safety net" => game with { Faults = [CommanderGameFailure.SafetyNet] },
            "fallback" => game with { Faults = [CommanderGameFailure.Fallback] },
            "rejected answer" => game with { Faults = [CommanderGameFailure.RejectedAnswer] },
            "duplicate standing" => game with { Standing = [game.Standing[0], game.Standing[0]] },
            "bad departure" => game with { Standing = [game.Standing[0], game.Standing[1] with { LeftOnTurn = 201 }] },
            _ => game with { LastPrompt = new("B", PrivateText) },
        });
        var report = fixture.Read(document, exit: 1);
        Assert.Equal(CommanderAcceptanceOutcome.GameplayFailed, report.Outcome);
        Assert.Equal(1, report.ExitCode);
        Assert.False(report.GamesVerified);
        Assert.Equal((9, 18, 8, 9), (report.ExecutedCases, report.ObservedGames, report.Winners, report.RulesDraws));
        Assert.Equal(new CommanderFailureCount(expected, 1), Assert.Single(report.Failures));
        Assert.DoesNotContain(PrivateText, JsonSerializer.Serialize(report));
        Assert.Throws<InvalidDataException>(() => fixture.Read(document));
    }

    [Fact]
    public void NamedDecksUseTheCanonicalManifestAndRejectAnUnknownNameOrChangedList()
    {
        Assert.Equal(40, NamedCommanderAcceptance.Manifests.Count);
        Assert.All(StockCommanderLists.Manifests, stock =>
            Assert.Equal(stock.Value, NamedCommanderAcceptance.Manifests[stock.Key]));
        Assert.Throws<InvalidDataException>(() => NamedCommanderAcceptance.ParseSelection("Unknown deck"));
        Assert.Throws<InvalidDataException>(() => NamedCommanderAcceptance.ParseSelection($"{StockNames[0]}, {StockNames[0]}"));
        Assert.Throws<InvalidDataException>(() => NamedFixture(changedList: true));
        var plan = NamedFixture();
        Assert.Equal(2, plan.Tables["Synthetic deck"].List.Count);
        Assert.Equal([1, 99], plan.Tables["Synthetic deck"].List.Select(row => row.Count));
        Assert.Equal([0, 1, 0, 1], plan.Games.Select(game => game.Seed));
        Assert.Equal([2, 2, 4, 4], plan.Games.Select(game => game.DeckOrder.Length));
        Assert.Equal([0, 1, 0, 1], plan.Games.Select(game => Array.IndexOf(game.DeckOrder, "Synthetic deck")));
        var group = NamedFixture(selected: StockNames);
        Assert.Equal(18, group.Games.Count);
        Assert.Equal(StockNames, group.Games[^2].DeckOrder);
        Assert.Equal([StockNames[3], .. StockNames.Take(3)], group.Games[^1].DeckOrder);
    }

    [Fact]
    public void ACardRefusedAtOnlyOneTableSizeBlocksNamedGames()
    {
        var plan = NamedFixture();
        var identity = plan.Identity(Revision, Run);
        var admission = plan.Admission(EmbeddedCardRepository.Shared, (deck, _, seats) => deck.Name == "Synthetic deck" && seats == 4
            ? [new(DeckProblemKind.NotPlayable, "Synthetic A", PrivateText)] : []);
        var report = CommanderAcceptanceEvidence.ReadNamed(plan, identity, admission)!;
        Assert.Equal(CommanderAcceptanceOutcome.AdmissionBlocked, report.Outcome);
        Assert.Equal(new CommanderAdmissionCount("Synthetic deck", 4, 1, 0, 1), Assert.Single(admission, row => row.Problems > 0));
        Assert.Empty(report.Games);
        Assert.DoesNotContain(PrivateText, JsonSerializer.Serialize(report));
        using var stream = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.ReadNamed(plan, identity, admission, stream, 0));
    }

    [Theory]
    [InlineData(CommanderGameFailure.Timeout)]
    [InlineData(CommanderGameFailure.ContainedFault)]
    public void AFailedNamedGameHasNoWinnerOrRulesDraw(CommanderGameFailure fault)
    {
        var plan = NamedFixture();
        var fixture = Fixture();
        var identity = plan.Identity(Revision, Run);
        var admission = plan.Admission(EmbeddedCardRepository.Shared, (_, _, _) => []);
        var document = Trx(fixture with { Identity = identity }, true,
            (game, _) => game.Seed == 0 && game.DeckOrder.Length == 2 ? game with { Faults = [fault] } : game, named: plan);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));

        var report = CommanderAcceptanceEvidence.ReadNamed(plan, identity, admission, stream, 1)!;
        Assert.Equal(CommanderAcceptanceOutcome.GameplayFailed, report.Outcome);
        Assert.Null(report.Games[0].Winner);
        Assert.Equal(fault, Assert.Single(report.Games[0].Failures));
        Assert.Equal(3, report.Games.Count(game => game.Winner is not null));
        Assert.DoesNotContain(PrivateText, JsonSerializer.Serialize(report));

        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => CommanderAcceptanceEvidence.ReadNamed(plan,
            identity with { SourceRevision = new string('a', 40) }, admission, stream, 1));
    }

    private static NamedCommanderAcceptance NamedFixture(bool changedList = false, string[]? selected = null)
    {
        DeckListEntry[] canonical = [new("Synthetic A", 1), new("Synthetic B", 99)];
        var subject = new CommanderGateDeck("Synthetic deck", changedList
            ? [new("Synthetic A", 2), new("Synthetic B", 98)]
            : [new("Synthetic B", 50), new("Synthetic A", 1), new("Synthetic B", 49)]);
        CommanderGateDeck[] lists = [.. StockNames.Select(name => new CommanderGateDeck(name, canonical)), subject];
        var hashes = lists.ToDictionary(deck => deck.Name, _ => StockCommanderLists.HashManifest(canonical));
        return NamedCommanderAcceptance.Verify(selected ?? [subject.Name], lists, hashes);
    }

    private static Bundle Fixture(Func<CommanderGateDeck, ICardRepository, int, IReadOnlyList<DeckProblem>>? problems = null)
    {
        // These synthetic manifests verify the identifiers. The lists are never played.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Island\t1\t0\nPlains\t99\t0\n")));
        var stock = StockCommanderLists.Verify(StockNames.Select(name => new CommanderGateDeck(name, [new("Plains", 99), new("Island", 1)])).ToArray(),
            StockNames.ToDictionary(name => name, _ => hash));
        var identity = new CommanderEvidenceIdentity(Revision, stock.ManifestSetId, Run);
        var admission = CommanderAdmission.Audit(stock, Revision, EmbeddedCardRepository.Shared, problems ?? ((_, _, _) => [])).Summary;
        return new(stock, identity, admission);
    }

    private static XDocument Trx(Bundle fixture, bool failFirst = false,
        Func<CommanderGameObservation, bool, CommanderGameObservation>? change = null, NamedCommanderAcceptance? named = null)
    {
        var results = new XElement(Ns + "Results");
        var definitions = new XElement(Ns + "TestDefinitions");
        var entries = new XElement(Ns + "TestEntries");
        var cases = named is null
            ? CommanderAcceptanceEvidence.Cases(fixture.Stock).Select(game => (game.TestName,
                Games: CommanderAcceptanceEvidence.Seeds.Select(seed => new NamedCommanderGame(null, seed, game.DeckOrder)))).ToArray()
            : [(NamedCommanderAcceptance.TestName, named.Games.AsEnumerable())];
        for (var i = 0; i < cases.Length; i++)
        {
            var game = cases[i];
            var id = new Guid(0x1abcd + i, 0, 0, new byte[8]);
            var execution = new Guid(i + 100, 0, 0, new byte[8]);
            var observations = game.Games.Select(row =>
            {
                var observation = Game(fixture.Identity, row.DeckOrder, row.Seed);
                return CommanderAcceptanceEvidence.ObservationLine(change?.Invoke(observation, i == 0) ?? observation);
            });
            results.Add(new XElement(Ns + "UnitTestResult", new XAttribute("testName", game.TestName), new XAttribute("testId", id),
                new XAttribute("executionId", execution), new XAttribute("outcome", failFirst && i == 0 ? "Failed" : "Passed"),
                new XElement(Ns + "Output", new XElement(Ns + "StdOut", string.Join('\n', observations.Prepend(PrivateText))))));
            definitions.Add(new XElement(Ns + "UnitTest", new XAttribute("id", id), new XAttribute("name", game.TestName),
                new XAttribute("storage", @"c:\tests\majik.bot.tests.dll"),
                new XElement(Ns + "Execution", new XAttribute("id", execution)),
                new XElement(Ns + "TestMethod", new XAttribute("className", typeof(CommanderFullGameGateTests).FullName!),
                    new XAttribute("codeBase", @"C:\tests\Majik.Bot.Tests.dll"),
                    new XAttribute("name", game.TestName.Split('(')[0].Split('.')[^1]))));
            entries.Add(new XElement(Ns + "TestEntry", new XAttribute("testId", id), new XAttribute("executionId", execution)));
        }
        var failed = failFirst ? 1 : 0;
        var counters = new XElement(Ns + "Counters", new XAttribute("total", cases.Length), new XAttribute("executed", cases.Length),
            new XAttribute("passed", cases.Length - failed), new XAttribute("failed", failed));
        counters.Add(new[] { "error", "timeout", "aborted", "inconclusive", "passedButRunAborted", "notRunnable", "notExecuted",
            "disconnected", "warning", "completed", "inProgress", "pending" }.Select(name => new XAttribute(name, 0)));
        var warning = new XElement(Ns + "RunInfo", new XAttribute("outcome", "Warning"), new XElement(Ns + "Text", "Blame collector warning"));
        return new(new XElement(Ns + "TestRun", results, definitions, entries,
            new XElement(Ns + "ResultSummary", new XAttribute("outcome", failFirst ? "Failed" : "Completed"), counters,
                new XElement(Ns + "RunInfos", warning))));
    }

    private static CommanderGameObservation Game(CommanderEvidenceIdentity identity, string[] order, int seed)
    {
        var draw = seed == 1;
        var standing = Enumerable.Range(0, order.Length).Select(index =>
        {
            var seat = CommanderAcceptanceEvidence.Seat(index);
            return draw ? new CommanderGameStanding(seat, 1, LeaveReason.Lost, 200) :
                index == 0 ? new CommanderGameStanding(seat, 1, null, null) : new(seat, index + 1, LeaveReason.Lost, 201 - index);
        }).ToArray();
        return new(identity, order, seed, CommanderAcceptanceEvidence.Seat(GameFacade.FirstPlayerSlot(seed, order.Length)),
            draw ? "draw" : "A", 200, 1000, new("A", nameof(IPlayerAgent.ChoosePriorityActionAsync)), standing, []);
    }

    private sealed record Bundle(StockCommanderLists Stock, CommanderEvidenceIdentity Identity, CommanderAuditReport Admission)
    {
        internal CommanderAcceptanceSummary Read(XDocument document, int exit = 0)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
            return CommanderAcceptanceEvidence.Read(Stock, Identity, Admission, stream, exit);
        }
    }
}
