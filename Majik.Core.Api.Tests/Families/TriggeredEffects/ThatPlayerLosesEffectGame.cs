using System.Text.RegularExpressions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Life lost by the named drawer, caster or damaged player, optionally joined to life gained by the ability's controller
/// (CR 119.3, 603.2, 608.2c).</summary>
internal sealed partial class ThatPlayerLosesEffectGame : TriggeredEffectGame
{
    private const string SpellManaValue = "that player loses life equal to that spell's mana value";

    private sealed class NamedEvent
    {
        internal Player? Player { get; set; }
        internal int ManaValue { get; set; }
    }

    private readonly PerGame<NamedEvent> _events = new();

    [GeneratedRegex(@"^(?:that player loses|they lose) (?<n>\d+) life(?: and you gain (?<gain>\d+) life)?$")]
    private static partial Regex Words();

    internal override string Id => "that-player-loses";

    internal override (string Trigger, string Effect) Example => ("Whenever an opponent draws a card", "they lose 2 life");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == SpellManaValue || Words().IsMatch(effect) ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var named = new NamedEvent();
        _events[game] = named;
        if (words.Trigger.Contains(" casts ", StringComparison.Ordinal))
            game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
            {
                named.Player = e.Spell.Controller;
                named.ManaValue = e.AnnouncedManaValue;
            });
        else if (words.Trigger.Contains(" deals ", StringComparison.Ordinal))
            game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e => named.Player = e.TargetPlayer ?? named.Player);
        else
            game.Services.EventBus.Subscribe<CardDrawnEvent>(e =>
            {
                if (e.Player != you) named.Player = e.Player;
            });
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var effect = Words().Match(words.OwnWords!);
        var actor = _events[game];
        var amount = words.OwnWords == SpellManaValue ? actor.ManaValue
            : int.Parse(effect.Groups["n"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
        _ = int.TryParse(effect.Groups["gain"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture, out var gain);
        Assert.NotNull(actor.Player);
        var theirs = game.Players.ToList().IndexOf(actor.Player);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            var change = (seat == mine ? gain : 0) - (seat == theirs ? amount : 0);
            Assert.Equal(was[seat].Life + firings * change, now[seat].Life);
        }
    }
}
