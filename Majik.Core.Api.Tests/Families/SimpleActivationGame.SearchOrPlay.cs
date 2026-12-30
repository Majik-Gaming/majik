using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class SimpleActivationGame
{
    private Action? _checkSearchOrPlay;

    private void ArrangeSearchOrPlay()
    {
        const string Choose = "Exile the top ";
        const string Search = "Choose a card name. Search target opponent's graveyard, hand, and library";
        var start = _line.IndexOf(": ", StringComparison.Ordinal);
        if (start < 0) return;
        var effect = _line[(start + 2)..];
        if (effect.StartsWith(Choose, StringComparison.Ordinal)
            && effect.Contains(", then choose one of them. You may play that card this turn", StringComparison.Ordinal))
        {
            var count = LineText.NumberOf(effect[Choose.Length..effect.IndexOf(" cards", StringComparison.Ordinal)]);
            var exiled = _you.Zones.Library.GetCards().Take(count).Cast<Card>().ToArray();
            // Choose the last card to distinguish an actual choice from granting the first or all.
            _game.Script(_you).QueueLibraryPick(choices => choices.Single(card => card == exiled[^1]));
            _checkSearchOrPlay = () =>
            {
                exiled.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
                exiled[^1].RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(_you);
                exiled[..^1].Should().OnlyContain(card => card.RuntimeExileLandPlayAllowedPlayer == null);
            };
        }
        else if (effect.StartsWith(Search, StringComparison.Ordinal))
        {
            var target = _game.Players.First(player => player != _you);
            _instructionTarget = target;
            var held = _game.Place(target, "Lightning Bolt", ZoneType.Hand);
            var buried = _game.Place(target, "Lightning Bolt", ZoneType.Graveyard);
            var hidden = _game.Place(target, "Lightning Bolt", ZoneType.Library);
            var decoy = _game.Place(target, "Island", ZoneType.Library);
            _game.Script(_you).QueueCardName("Lightning Bolt");
            foreach (var card in new[] { held, buried, hidden })
                _game.Script(_you).QueueLibraryPick(choices => choices.Single(candidate => card == candidate));
            var draws = _game.Record<CardDrawnEvent>();
            var shuffled = _game.Record<LibraryShuffledEvent>();
            _checkSearchOrPlay = () =>
            {
                target.Zones.Exile.GetCards().Should().BeEquivalentTo([held, buried, hidden]);
                shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(target);
                if (effect.Contains("then draws a card", StringComparison.Ordinal))
                    draws.Should().ContainSingle().Which.Card.Should().BeSameAs(decoy);
                else
                    draws.Should().BeEmpty();
            };
        }
    }
}
