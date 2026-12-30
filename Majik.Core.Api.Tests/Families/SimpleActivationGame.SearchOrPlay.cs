using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class SimpleActivationGame
{
    private const string ExileTop = "Exile the top ";
    private Action? _checkSearchOrPlay;

    internal static bool ReadsTopExileChoice(string effect) => effect.StartsWith(ExileTop, StringComparison.Ordinal)
        && effect.Contains(", then choose one of them. You may play that card this turn", StringComparison.Ordinal);

    internal static bool ReadsNamedSearch(string effect) =>
        effect.StartsWith("Choose a card name. Search target opponent's graveyard, hand, and library", StringComparison.Ordinal);

    private void ArrangeSearchOrPlay()
    {
        var start = _line.IndexOf(": ", StringComparison.Ordinal);
        if (start < 0) return;
        var effect = _line[(start + 2)..];
        if (ReadsTopExileChoice(effect))
        {
            var count = LineText.NumberOf(effect[ExileTop.Length..effect.IndexOf(" cards", StringComparison.Ordinal)]);
            var exiled = _you.Zones.Library.GetCards().Take(count).Cast<Card>().ToArray();
            var next = _you.Zones.Library.GetCards().Skip(count).First();
            // Choose the last card to distinguish an actual choice from granting the first or all.
            _game.Script(_you).QueueLibraryPick(choices => choices.Single(card => card == exiled[^1]));
            _checkSearchOrPlay = () =>
            {
                exiled.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
                next.Zone.Should().Be(ZoneType.Library);
                exiled[^1].RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(_you);
                exiled[..^1].Should().OnlyContain(card => card.RuntimeExileLandPlayAllowedPlayer == null);
            };
        }
        else if (ReadsNamedSearch(effect))
        {
            var target = _game.Players.First(player => player != _you);
            _instructionTarget = target;
            var held = _game.Place(target, "Lightning Bolt", ZoneType.Hand);
            var buried = _game.Place(target, "Lightning Bolt", ZoneType.Graveyard);
            var hidden = _game.Place(target, "Lightning Bolt", ZoneType.Library);
            _game.Place(target, "Island", ZoneType.Library);
            _game.Script(_you).QueueCardName("Lightning Bolt");
            foreach (var card in new[] { held, buried, hidden })
                _game.Script(_you).QueueLibraryPick(choices => choices.Single(candidate => card == candidate));
            _game.Script(_you).QueueLibraryPick(_ => null);
            var draws = _game.Record<CardDrawnEvent>();
            var shuffled = _game.Record<LibraryShuffledEvent>();
            var exiledBefore = target.Zones.Exile.CardsView.ToArray();
            _checkSearchOrPlay = () =>
            {
                target.Zones.Exile.GetCards().Where(card => card != _source).Should().BeEquivalentTo([.. exiledBefore, held, buried, hidden]);
                shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(target);
                if (effect.Contains("then draws a card", StringComparison.Ordinal))
                    draws.Should().ContainSingle().Which.Player.Should().BeSameAs(target);
                else
                    draws.Should().BeEmpty();
            };
        }
    }
}
