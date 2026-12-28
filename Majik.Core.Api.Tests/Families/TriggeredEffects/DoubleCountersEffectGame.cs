using System.Runtime.CompilerServices;
using Majik.Core.CardText.Families;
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
    private readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, KeyValuePair<CounterType, int>[]>> _counts = [];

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
        var kind = KindOf(words);
        using var scope = game.Game.EnterScope();
        foreach (var target in named)
        {
            if (!target.Counters.HasAny)
            {
                CountersService.Add(target, CounterType.Charge, 2, byEffect: false);
                if (kind != CounterType.MinusOneMinusOne)
                    CountersService.Add(target, CounterType.PlusOnePlusOne, 1, byEffect: false);
            }
            if (kind is not null && target.Counters.Count(kind) == 0)
                CountersService.Add(target, kind, 1, byEffect: false);
            before[target] = [.. target.Counters.All];
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var before = _counts.GetOrCreateValue(game);
        var kind = KindOf(words);
        foreach (var target in named)
        {
            if (!target.IsPresentOnBattlefield) continue;
            var multiplier = 1;
            for (var i = 0; i < firings; i++) multiplier *= words.Doubler == target.Controller ? 3 : 2;
            foreach (var (counter, count) in before[target])
                Assert.Equal(count * (kind is null || counter == kind ? multiplier : 1), target.Counters.Count(counter));
        }
    }

    private static CounterType? KindOf(TriggeredWords words)
    {
        var instruction = words.OwnWords!;
        if (instruction.StartsWith(Prefix + "each kind of counter ", StringComparison.Ordinal)) return null;
        var end = instruction.IndexOf(" counters on ", StringComparison.Ordinal);
        return CounterWords.ForDoubling(instruction[Prefix.Length..end])!.Counter;
    }
}
