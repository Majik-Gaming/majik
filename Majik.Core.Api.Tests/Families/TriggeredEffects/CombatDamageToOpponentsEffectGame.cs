using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CombatDamageToOpponentsEffectGame : TriggeredEffectGame
{
    private const string HitOpponent = "Whenever ~ deals combat damage to an opponent";
    private const string HitPlayer = "Whenever ~ deals combat damage to a player";
    private const string ToOpponents = "deals that much damage to each opponent";
    private const string ToOthers = "deals that much damage to each other opponent";

    private readonly ConditionalWeakTable<TestGame, Combat> _games = [];

    private sealed record Combat(Func<Permanent?> Source, IReadOnlyList<CombatDamageDealtEvent> Damage);

    internal override string Id => "combat-damage-to-opponents";
    internal override (string Trigger, string Effect) Example => (HitOpponent, "it " + ToOthers);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger is HitOpponent or HitPlayer && effect is "it " + ToOpponents or "~ " + ToOpponents or "it " + ToOthers or "~ " + ToOthers
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        _games.Add(game, new(source, game.Record<CombatDamageDealtEvent>()));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var combat = _games.GetValue(game, _ => throw new InvalidOperationException("The combat witness was not arranged."));
        var damage = combat.Damage.Where(hit => hit.Source == combat.Source() && hit.TargetPlayer is not null).ToArray();
        Assert.Equal(firings, damage.Length);
        var other = words.OwnWords!.EndsWith(ToOthers, StringComparison.Ordinal);
        for (var index = 0; index < game.Players.Count; index++)
        {
            var seat = game.Players[index];
            var dealt = seat == you ? 0 : damage.Where(hit => !other || hit.TargetPlayer != seat).Sum(hit => hit.Amount);
            Assert.Equal(was[index].Life - dealt, now[index].Life);
            Assert.Equal(was[index].Hand.Count, now[index].Hand.Count);
        }
    }
}
