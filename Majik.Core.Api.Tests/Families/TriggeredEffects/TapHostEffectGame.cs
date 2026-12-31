using System.Text.RegularExpressions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"tap enchanted creature" (CR 701.26a) and "you become the monarch" (CR 726.2), alone, joined, or followed by a
/// scry. The host is tapped even when the Aura has left (CR 608.2h).</summary>
internal sealed partial class TapHostEffectGame : TriggeredEffectGame
{
    [GeneratedRegex(@"^(?:(?<tap>tap enchanted (?:creature|permanent))(?: and (?<crown>you become the monarch)| and (?<clue>investigate))?"
        + @"(?:, then (?:scry (?<scry>\d+)|proliferate))?|(?<crown>you become the monarch))$")]
    private static partial Regex Words();

    internal override string Id => "tap-host";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "tap enchanted creature");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (Words().Match(effect) is not { Success: true } match) return null;
        var tap = match.Groups["tap"].Value;
        return new(trigger, tap.Length > 0 ? tap["tap ".Length..] : "~", 0, 0, [], null, 0, [])
        {
            Own = this,
            OwnWords = effect,
            Looks = match.Groups["scry"].Success ? [$"scry {match.Groups["scry"].Value}"] : [],
        };
    }

    private static bool Proliferates(TriggeredWords words) => words.OwnWords!.EndsWith("proliferate", StringComparison.Ordinal);

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (!Proliferates(words)) return;
        var opponent = InstructionGame.Opponent(game, you);
        opponent.AddPoisonCounters(1);
        game.Script(you).QueueChoice(_ => [opponent]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        if (Proliferates(words)) Assert.Equal(1 + firings, InstructionGame.Opponent(game, you).PoisonCounters);
        // CR 701.16a, 614.1a: one Clue a firing, two under Doubling Season.
        if (words.OwnWords!.EndsWith("investigate", StringComparison.Ordinal))
            Assert.Equal(firings * (words.Doubler == you ? 2 : 1),
                you.Zones.Battlefield.GetCards().Count(card => card.Name == "Clue Token"));
        if (words.Subject != "~")
        {
            Assert.NotEmpty(named);
            Assert.All(named.Where(p => p.Zone == ZoneType.Battlefield), p => Assert.Equal(firings > 0, p.IsTapped));
        }
        Assert.Same(firings > 0 && words.OwnWords!.Contains("monarch", StringComparison.Ordinal) ? you : null, game.Game.Monarch);
    }
}
