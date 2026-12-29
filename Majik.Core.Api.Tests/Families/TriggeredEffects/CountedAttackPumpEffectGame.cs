using System.Runtime.CompilerServices;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CountedAttackPumpEffectGame : TriggeredEffectGame
{
    private sealed class Witness
    {
        internal HashSet<Player> Defenders { get; } = [];
        internal Dictionary<Permanent, (int Power, int Toughness)> Before { get; } = [];
        internal Dictionary<Permanent, (int Power, int Toughness)> After { get; } = [];
    }

    private readonly ConditionalWeakTable<TestGame, Witness> _witnesses = new();

    internal override string Id => CountedAttackPumpRow.Name;

    internal override (string Trigger, string Effect) Example =>
        ("Whenever ~ attacks", "creatures you control" + CountedAttackPumpInAGameTests.Pump);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Example.Trigger && effect.EndsWith(CountedAttackPumpInAGameTests.Pump, StringComparison.Ordinal)
        && effect[..^CountedAttackPumpInAGameTests.Pump.Length] is "creatures you control" or "other creatures you control"
            or "attacking creatures you control" or "other attacking creatures"
            ? new(trigger, effect[..^CountedAttackPumpInAGameTests.Pump.Length], 0, 0, [], null, 0, [])
                { Own = this }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var witness = new Witness();
        _witnesses.Add(game, witness);
        game.Services.EventBus.Subscribe<CreatureAttacksEvent>(attack =>
        {
            if (attack.Attacker.Controller == you && attack.DefendingPlayerOrPlaneswalker is Player defender)
                witness.Defenders.Add(defender);
        });
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var before = _witnesses.GetValue(game, _ => throw new InvalidOperationException("The witness was not arranged.")).Before;
        before.Clear();
        foreach (var card in named)
            before.Add(card, (card.GetEffectivePower(), card.GetEffectiveToughness()));
    }

    internal override void Observe(TestGame game)
    {
        // Check is called after cleanup. Keep the power and toughness from the last snapshot during the attack.
        if (_witnesses.TryGetValue(game, out var witness))
            foreach (var card in witness.Before.Keys)
                witness.After[card] = (card.GetEffectivePower(), card.GetEffectiveToughness());
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.True(_witnesses.TryGetValue(game, out var witness));
        Assert.NotEmpty(named);
        Assert.NotEmpty(witness.Defenders);
        var bonus = firings * witness.Defenders.Count;
        foreach (var card in named)
        {
            var size = witness.Before[card];
            Assert.Equal((size.Power + bonus, size.Toughness + bonus), witness.After[card]);
        }
        _witnesses.Remove(game);
    }
}
