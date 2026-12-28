using System.Runtime.CompilerServices;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ThatPlayerDrawEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, List<SpellCastEvent>> _casts = [];

    internal override string Id => "that-player-draw";
    internal override (string Trigger, string Effect) Example => (EachPlayerStepEventGame.Draw, "that player draws an additional card");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Cards(effect) > 0 ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (words.Trigger.Contains(" casts ", StringComparison.Ordinal))
            _casts.Add(game, game.Record<SpellCastEvent>());
        foreach (var seat in game.Players)
            for (var i = 0; i < 8; i++) game.Place(seat, "Forest", ZoneType.Library);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        // The step games use the last opponent. For a cast, read the caster from the spell's event.
        var drawer = _casts.TryGetValue(game, out var casts) ? Assert.Single(casts).Spell.Controller
            : game.Players.Last(player => player != you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count + (game.Players[seat] == drawer ? firings * Cards(words.OwnWords!) : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }

    internal static int Cards(string words)
    {
        const string prefix = "that player draws ";
        if (!words.StartsWith(prefix, StringComparison.Ordinal)) return 0;
        if (words.AsSpan(prefix.Length) is "an additional card") return 1;
        var count = words[prefix.Length..].Replace(" additional", "", StringComparison.Ordinal);
        return count switch
        {
            "a card" => 1,
            "two cards" => 2,
            "three cards" => 3,
            "four cards" => 4,
            "five cards" => 5,
            "six cards" => 6,
            "seven cards" => 7,
            _ => 0,
        };
    }
}
