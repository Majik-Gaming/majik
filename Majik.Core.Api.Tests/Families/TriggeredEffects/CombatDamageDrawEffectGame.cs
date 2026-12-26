using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>One draw per damage in the hit (CR 120.4b, 121.2), with the draw before the discard in a joined line (CR 608.2c).</summary>
internal sealed class CombatDamageDrawEffectGame : TriggeredEffectGame
{
    private const string Draw = "draw that many cards";
    private const string DrawDiscard = Draw + ", then discard a card";
    private const string OptionalDraw = "you may " + Draw;

    internal override string Id => "combat-damage-draw";

    internal override (string Trigger, string Effect) Example => ("Whenever ~ deals combat damage to a player", Draw);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is Draw or OptionalDraw or DrawDiscard
        && (trigger.EndsWith(" deals combat damage to a player", StringComparison.Ordinal)
            || trigger.EndsWith(" deals combat damage to an opponent", StringComparison.Ordinal))
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = effect == OptionalDraw }
            : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        // The combat fixture sends only the creature(s) described by these heads at a player.
        var damage = game.Services.TurnState.DamageDealtToOpponents(you);
        Assert.True(damage > 0);
        var discarded = words.OwnWords == DrawDiscard ? firings : 0;
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var draws = game.Players[seat] == you ? damage : 0;
            var discards = game.Players[seat] == you ? discarded : 0;
            Assert.Equal(was[seat].Library - draws, now[seat].Library);
            Assert.Equal(was[seat].Hand.Count + draws - discards, now[seat].Hand.Count);
            Assert.Equal(was[seat].Graveyard.Count + discards, now[seat].Graveyard.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
