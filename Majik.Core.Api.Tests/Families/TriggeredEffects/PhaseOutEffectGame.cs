using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PhaseOutEffectGame : TriggeredEffectGame
{
    internal override string Id => "phase-out";
    internal override bool Aims => true;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", PhaseOutInstructionGame.Joined);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var end = effect.EndsWith(" phases out", StringComparison.Ordinal) ? " phases out"
            : effect.EndsWith(" phase out", StringComparison.Ordinal) ? " phase out" : null;
        if (end is null || effect == GoadThenPhaseOutEffectGame.Words) return null;
        var subject = effect[..^end.Length];
        if (subject is "~" or "this creature") subject = "~";
        else
        {
            if (subject.StartsWith("it and ", StringComparison.Ordinal)) subject = subject["it and ".Length..];
            if (!subject.Contains("target ", StringComparison.Ordinal)) return null;
        }
        return new(trigger, subject, 0, 0, [], null, 0, []) { Own = this, OwnWords = effect };
    }

    internal override bool ChangesUnnamed(Permanent permanent) => permanent.IsPhasedOut
        && permanent.Abilities.OfType<TriggeredAbility>().Any(ability => ability.DefinedEffect is
            EffectDef.PhaseOut { Who: Affected.Target { JoinedSource: not null } });

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.All(named, permanent => Assert.Equal(firings > 0, permanent.IsPhasedOut));
    }
}
