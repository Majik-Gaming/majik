using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A goad, a counter on the source, and then the source phases out (CR 608.2c, 701.15a, 702.26b).</summary>
internal sealed class GoadThenPhaseOutEffectGame : TriggeredEffectGame
{
    internal const string Words =
        "goad up to one target creature you don't control and put a +1/+1 counter on ~. ~ phases out";

    internal override string Id => "goad-then-phase-out";
    internal override bool Aims => true;
    internal override (string Trigger, string Effect) Example => ("At the beginning of your end step", Words);

    internal override TriggeredWords? Read(string trigger, string effect) => effect == Words
        ? new(trigger, "target creature you don't control", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override bool ChangesUnnamed(Permanent permanent)
    {
        if (!permanent.IsPhasedOut || !permanent.Abilities.OfType<TriggeredAbility>().Any(ability =>
            ability.DefinedEffect is EffectDef.Instructions { Steps: [EffectDef.Goad, EffectDef.PutCounters, EffectDef.PhaseOut] })) return false;
        // Once only: a source that is away does not trigger again before it is back.
        Assert.Equal(1, permanent.Counters.Count(CounterType.PlusOnePlusOne));
        return true;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.Equal(firings > 0, game.Game.IsGoadedBy(you, Assert.Single(named)));
    }
}
