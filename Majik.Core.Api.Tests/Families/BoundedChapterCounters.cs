using FluentAssertions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BoundedChapterCounters : ChapterEffectProof
{
    private readonly List<CounterAddedEvent> _placements;
    private readonly Permanent[] _targets;

    internal BoundedChapterCounters(ChapterDef frame, Scene scene)
    {
        var game = scene.Game;
        var you = scene.You;
        _placements = game.Record<CounterAddedEvent>();
        _targets = Enumerable.Range(0, Math.Min(2, frame.Targets[0].Max))
            .Select(_ => TriggerEventGame.Creature(game, you)).ToArray();
        if (TargetPhraseFamily.Print(frame.Targets[0]).Contains("tapped", StringComparison.Ordinal))
        {
            using var scope = game.Game.EnterScope();
            foreach (var target in _targets) target.Tap();
        }
        game.Script(you).OtherTargets = request => [.. _targets.Where(request.LegalCandidates.Contains).Take(request.MaxTargets)];
    }

    internal override int EachTime(EffectDef expected) => _targets.Length * ((EffectDef.PutCounters)expected).Count;

    internal override int Done() => _placements.Where(placement => _targets.Contains(placement.Target)).Sum(placement => placement.Amount);

    internal override void Check(EffectDef expected, int turns)
    {
        var put = (EffectDef.PutCounters)expected;
        _placements.Where(placement => _targets.Contains(placement.Target))
            .Should().OnlyContain(placement => placement.CounterType == put.Counter && placement.Amount == put.Count);
    }
}
