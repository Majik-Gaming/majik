using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ThatPlayerDrawInstructionGame : TriggerInstructionGame
{
    private readonly ConditionalWeakTable<TestGame, IReadOnlyList<TriggeredAbilityTriggeredEvent>> _firings = [];

    internal override string Id => "that-player-draw";
    internal override IReadOnlyList<string> Words =>
        ["that player draws a card", "that player draws an additional card", "that player draws two additional cards",
         "that player draws seven cards"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at.NoNamedPlayer(head) ?? (at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head, drawsForOtherPlayers: true) : null);

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        _firings.Add(game, game.Record<TriggeredAbilityTriggeredEvent>());
        if (words.Contains(" seven ", StringComparison.Ordinal))
            foreach (var seat in game.Players)
                for (var i = 0; i < 24; i++) game.Place(seat, "Island", Majik.Core.Zones.ZoneType.Library);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var drawn = game.Record<CardDrawnEvent>();
        var cards = words.Contains(" seven ", StringComparison.Ordinal) ? 7
            : words.Contains(" two ", StringComparison.Ordinal) ? 2 : 1;
        return times =>
        {
            var seats = _firings.GetValue(game, _ => []).Select(firing => firing.Ability).OfType<TriggeredAbility>()
                .Where(firing => firing.Source == source).Select(firing => firing.TriggeringPlayer).ToArray();
            Assert.Equal(times * cards, drawn.Count);
            foreach (var player in game.Players)
                Assert.Equal(seats.Count(seat => seat == player) * cards, drawn.Count(draw => draw.Player == player));
        };
    }
}
