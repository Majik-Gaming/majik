using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SkipTurnsEffectGame : TriggeredEffectGame
{
    private const string ReturnOthers = "return all other creatures to their owners' hands and ";

    internal override string Id => "skip-turns";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "you skip your next two turns");

    internal static int Count(string words) => words.TrimEnd('.').ToLowerInvariant() switch
    {
        "you skip your next turn" => 1,
        "you skip your next two turns" => 2,
        _ => 0,
    };

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var returning = effect.StartsWith(ReturnOthers, StringComparison.Ordinal);
        var words = returning ? effect[ReturnOthers.Length..] : effect;
        return Count(words) > 0 ? new(trigger, returning ? "other creatures" : "~", 0, 0, [], null, 0, [])
            { Own = this, OwnWords = effect } : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (words.OwnWords!.StartsWith(ReturnOthers, StringComparison.Ordinal))
            game.Place(InstructionGame.Opponent(game, you), "Grizzly Bears");
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var returning = words.OwnWords!.StartsWith(ReturnOthers, StringComparison.Ordinal);
        var count = Count(returning ? words.OwnWords[ReturnOthers.Length..] : words.OwnWords);
        foreach (var seat in game.Players)
            Assert.Equal(seat == you ? count * firings : 0, game.Services.ExtraTurns.SkipsScheduledFor(seat));
        if (!returning) return;
        foreach (var creature in named)
        {
            Assert.Equal(firings > 0 ? ZoneType.Hand : ZoneType.Battlefield, creature.Zone);
            if (firings > 0) Assert.Contains(creature, creature.Owner!.Zones.Hand.CardsView);
        }
    }
}
