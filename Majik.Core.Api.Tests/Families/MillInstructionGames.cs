using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observes the printed mill independently of the definition reader (CR 701.17).</summary>
internal sealed partial record MillInstructionGame(string Subject, int Count)
{
    [GeneratedRegex(@"^(?:(?<subject>you|target player|target opponent|each player|each opponent|that player|defending player) )?mills? (?<count>a|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty) cards?$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    internal static MillInstructionGame? Read(string words)
    {
        if (!words.Contains("mill", StringComparison.OrdinalIgnoreCase)) return null;
        if (words.StartsWith("you may ", StringComparison.OrdinalIgnoreCase)) words = words["you may ".Length..];
        if (words.StartsWith("have ", StringComparison.OrdinalIgnoreCase)) words = words["have ".Length..];
        var match = Pattern().Match(words);
        if (!match.Success) return null;
        var amount = match.Groups["count"].Value;
        var count = amount == "a" ? 1 : Array.IndexOf(
            new[] { "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
                "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty" }, amount) + 2;
        return new(match.Groups["subject"].Value.ToLowerInvariant(), count);
    }

    internal static int ActivationCount(PrintedActivation printed, Player seat, Player you, Player? chosen, int library)
    {
        if (printed.SharedInstruction is { } shared && Read(shared.Words) is { } mill)
            return mill.Names(seat, you, chosen) ? Math.Min(mill.Count, library) : 0;
        return seat == you || printed.EachPlayerMills ? Math.Min(printed.Mill, library) : 0;
    }

    internal static IEnumerable<string> Mutations(string line)
    {
        var comma = line.LastIndexOf('^');
        if (comma < 0 || Read(line[(comma + 1)..].Trim().TrimEnd('.')) is not { } mill) yield break;
        var verb = line.LastIndexOf("mill", StringComparison.Ordinal);
        var amount = line.IndexOf(' ', verb);
        yield return line[..(amount + 1)] + (mill.Count == 1 ? "two cards." : "a card.");
        if (!line.Contains("you may", StringComparison.Ordinal))
            yield return line[..(comma + 1)] + (mill.Subject is "" or "you" ? " each opponent mills a card." : " mill a card.");
    }

    internal bool Targets => Subject is "target player" or "target opponent";
    internal bool Names(Player seat, Player you, Player? chosen) => Subject switch
    {
        "" or "you" => seat == you,
        "each player" => true,
        "each opponent" => seat != you,
        _ => seat == chosen,
    };

    internal Action<int> Watch(TestGame game, Player you, Player? chosen)
    {
        var before = game.Players.Select(seat => (Seat: seat, Cards: seat.Zones.Library.GetCards().ToArray())).ToArray();
        return times =>
        {
            foreach (var (seat, cards) in before)
            {
                var count = Names(seat, you, chosen) ? Math.Min(times * Count, cards.Length) : 0;
                Assert.Equal(cards.Skip(count), seat.Zones.Library.GetCards());
                Assert.All(cards.Take(count), card => Assert.Contains(card.Zone, new[] { ZoneType.Graveyard, ZoneType.Exile }));
            }
        };
    }

    internal static void Aim(TestGame game, Player you)
    {
        var script = game.Script(you);
        var other = script.OtherTargets;
        var target = InstructionGame.Opponent(game, you);
        script.OtherTargets = request => request.Effect is EffectDef.Mill or EffectDef.MayPay { Then: EffectDef.Mill }
            ? [Assert.Single(request.LegalCandidates, candidate => ReferenceEquals(candidate, target))]
            : other?.Invoke(request) ?? throw new InvalidOperationException($"Unexpected target request: {request.Description}");
    }

    internal static Player EventRecipient(TestGame game, Player you, string head) =>
        head.StartsWith("At the beginning of each ", StringComparison.Ordinal)
            ? game.Context(you).ActivePlayer : InstructionGame.Opponent(game, you);
}

internal sealed class MillTriggeredEffectGame : TriggeredEffectGame
{
    internal override string Id => "players-mill";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "target player mills two cards");

    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !line.RecordText.Contains(" mill", StringComparison.Ordinal) || !EmbeddedCardRepository.HasFactory(card.Name)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line.RecordText, card, out _)?.Effect is not EffectDef.Mill;

    internal override TriggeredWords? Read(string trigger, string effect) => MillInstructionGame.Read(effect) is null
        ? null : new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal),
        };

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (MillInstructionGame.Read(words.OwnWords!)!.Targets) MillInstructionGame.Aim(game, you);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var mill = MillInstructionGame.Read(words.OwnWords!)!;
        var chosen = mill.Targets ? InstructionGame.Opponent(game, you)
            : words.Trigger.StartsWith("At the beginning of each ", StringComparison.Ordinal)
                ? game.Context(you).ActivePlayer : Table.Of(game).Foe;
        for (var i = 0; i < game.Players.Count; i++)
        {
            var before = was[i].Library;
            var count = mill.Names(game.Players[i], you, chosen) ? Math.Min(before, firings * mill.Count) : 0;
            Assert.Equal(before - count, now[i].Library);
        }
    }
}
