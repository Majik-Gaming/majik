using System.Collections.Concurrent;
using System.Reflection;
using Majik.Core.CardText;
using Majik.Core.Game;
using Xunit.Sdk;

namespace Majik.TestSupport;

/// <summary>Runs the games a modal claim cites so table generation can check the claim against resolution.</summary>
public sealed class ModalProofReplay
{
    private readonly Dictionary<(MethodInfo Method, DataAttribute? Case), IReadOnlyList<ModalResolution>> _games = new();

    public void Verify(string card, IReadOnlyList<PrintedLine> lines, PrintedLine line, LineProofClaim claim,
        int? seats = null)
    {
        var method = claim.Method ?? throw new InvalidOperationException(
            $"{card} line {line.Number}: {claim.Test} has no game to replay for its modal claim.");
        var key = (method, claim.Case);
        if (!_games.TryGetValue(key, out var games))
            _games.Add(key, games = Run(method, claim.Case, claim.Test));
        if (claim.IsRestrictionCheck) return;

        var modeCount = line.Parts.Count - 1;
        if (lines.Count(other => other.IsModal && other.Face == line.Face && other.Parts.Count == line.Parts.Count) != 1)
            throw new InvalidOperationException($"{card} line {line.Number}: the game cannot identify this modal line uniquely.");

        var played = games
            .Where(game => game.Face == (line.Face ?? card) && game.ModeCount == modeCount
                && (seats is null || game.Seats == seats))
            .SelectMany(game => game.Modes)
            .Select(mode => mode + 1)
            .ToHashSet();
        var missing = claim.Modes.Except(played).Order().ToArray();
        if (missing.Length != 0 || played.Count == 0)
        {
            var detail = missing.Length == 0 ? "the modal line" : $"mode(s) {string.Join(", ", missing)}";
            var table = seats is null ? "" : $" at {seats} seats";
            throw new InvalidOperationException(
                $"{card} line {line.Number}: {claim.Test} did not resolve {detail}{table}.");
        }
    }

    private static IReadOnlyList<ModalResolution> Run(MethodInfo method, DataAttribute? which, string test)
    {
        var results = new ConcurrentQueue<ModalResolution>();
        foreach (var arguments in ProofCases.Of(method, which, test))
            ProofCases.Rethrow(ProofCases.Run(method, arguments, game => game.ProofObservers = new(Modal: results.Enqueue), test));
        return results.ToArray();
    }
}
