using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.41, 608.2c. A spell's support can be a step with its own optional target slot.</summary>
internal sealed class SupportCountersRow : TriggerInstructionRow
{
    internal override string Id => "joined-support";
    internal override bool HasTriggerRoute => false;
    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords => [SupportCounters.Prefix];
    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters { IsSupport: true };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PutCounters
    {
        IsSupport: true, Count: 1, Who: Affected.Target { Distributive: true, JoinedSource: null },
    } put && put.Counter == CounterType.PlusOnePlusOne;

    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        InstructionRows.Starts(phrase.Text, SupportCounters.Prefix)
            ? SupportCounters.Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        Matches(effect) ? SupportCounters.Render((EffectDef.PutCounters)effect, renderer) : null;
}
