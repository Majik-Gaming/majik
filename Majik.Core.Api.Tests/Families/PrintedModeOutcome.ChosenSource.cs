using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    internal const string PreventChosenSource = "Prevent all damage a source of your choice would deal this turn";

    /// <summary>The source the modal games name: another player's large creature.</summary>
    internal static Permanent ChosenSourceOf(TestGame game) =>
        game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Single(body => body.Name == "Craw Wurm");

    // CR 615.1, 609.7a: everything the chosen source would deal, to anybody, in combat or not; nothing else.
    private void CheckChosenSourceIsPrevented()
    {
        var chosen = ChosenSourceOf(_game);
        _releaseChecks.Add(context =>
        {
            using var scope = _game.Game.EnterScope();
            var bodies = _game.Players.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>()).ToList();
            var sources = bodies.Where(body => body.IsEffectivelyCreature()).ToList();
            sources.Should().Contain(chosen).And.HaveCountGreaterThan(1);
            foreach (var source in sources)
                foreach (var recipient in _game.Players.Cast<object>()
                    .Append(sources.First(body => !ReferenceEquals(body, source))))
                    foreach (var combat in new[] { false, true })
                        Dealt(_game, source, recipient, combat).Should().Be(ReferenceEquals(source, chosen) ? 0 : 3,
                            $"{context}: {source.Name} to {(recipient as Player)?.Name ?? ((ICard)recipient).Name}, combat {combat}");
        });
    }

    /// <summary>What would be dealt of 3 damage. Nothing is dealt.</summary>
    internal static int Dealt(TestGame game, Permanent source, object recipient, bool combat) =>
        DamageFunnel.IntentFor(recipient, 3, source, combat) is { } intent
            ? game.Services.Replacements.PreviewDamageSequence(greatest: false)(intent)?.Amount ?? 0 : 0;
}
