using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DoubleCountersEffectGame : TriggeredEffectGame
{
    private const string Prefix = "double the number of ";
    private readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, (int Size, int Charge)>> _counts = [];

    internal override string Id => "double-counters";
    internal override bool Aims => true;
    internal override (string Trigger, string Effect) Example => (DoubleCountersInAGameTests.Head, DoubleCountersInAGameTests.Instruction);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (!effect.StartsWith(Prefix, StringComparison.Ordinal) || effect.Contains('.')) return null;
        var on = effect.IndexOf(" on ", Prefix.Length, StringComparison.Ordinal);
        if (on < 0) return null;
        var subject = effect[(on + 4)..];
        if (subject.StartsWith("each of ", StringComparison.Ordinal)) subject = subject["each of ".Length..];
        return new(trigger, subject, 0, 0, [], null, 0, []) { Own = this, OwnWords = effect };
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var before = _counts.GetOrCreateValue(game);
        before.Clear();
        using var scope = game.Game.EnterScope();
        foreach (var target in named)
        {
            if (!target.Counters.HasAny)
            {
                CountersService.Add(target, CounterType.PlusOnePlusOne, 1, byEffect: false);
                CountersService.Add(target, CounterType.Charge, 2, byEffect: false);
            }
            before[target] = (target.Counters.Count(CounterType.PlusOnePlusOne), target.Counters.Count(CounterType.Charge));
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var before = _counts.GetOrCreateValue(game);
        var all = words.OwnWords!.StartsWith(Prefix + "each kind of counter ", StringComparison.Ordinal);
        var size = all || words.OwnWords.StartsWith(Prefix + "+1/+1 counters ", StringComparison.Ordinal);
        var charge = all || words.OwnWords.StartsWith(Prefix + "charge counters ", StringComparison.Ordinal);
        foreach (var target in named)
        {
            if (!target.IsPresentOnBattlefield) continue;
            var multiplier = 1;
            for (var i = 0; i < firings; i++) multiplier *= words.Doubler == target.Controller ? 3 : 2;
            Assert.Equal(before[target].Size * (size ? multiplier : 1), target.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(before[target].Charge * (charge ? multiplier : 1), target.Counters.Count(CounterType.Charge));
        }
    }
}
