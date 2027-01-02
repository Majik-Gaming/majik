using System.Globalization;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Put [N] +1/+1 counters on [a target, each of several targets, or each permanent of a group]." as a spell paragraph
/// of an instant or sorcery, an adventurer card's inset read alone (CR 113.3a, 115.1a, 122.6, 716.3b, 721.3b), read by
/// <see cref="SpellLineFamily"/>. A group is picked as the spell resolves and is not a target (CR 608.2c); each target is
/// checked then, and an illegal one gets nothing (CR 608.2b). Each permanent gets its counters as one placement, so a
/// replacement applies to them once for that permanent (CR 614.16). The parameters are <c>count;recipient</c>, the
/// recipient in its printed words.</summary>
public sealed class PutCountersSpellFamily : SpellLineFamily
{
    public const string FamilyName = "put-counters-spell";
    private const string Verb = "Put ";
    private const string On = " on ";

    public PutCountersSpellFamily() : base(FamilyName, "CR 113.3a", "CR 115.1a", "CR 122.1a", "CR 122.6", "CR 608.2b",
        "CR 608.2c", "CR 614.16") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447" };

    protected override bool ReadsInsetFaces => true;

    private protected override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Support ", StringComparison.Ordinal)
        || paragraph.StartsWith(Verb, StringComparison.Ordinal) && (paragraph.Contains("+1/+1 counter", StringComparison.Ordinal)
            || paragraph.Contains("shield counter", StringComparison.Ordinal));

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.PutCounters>(NodeKind.Effect, words with { ExactX = true });

    // Counters on a battlefield target in the first slot or on a group.
    private protected override bool Accepts(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.PutCounters put || (put.Counter != CounterType.PlusOnePlusOne && put.Counter != CounterType.Shield)
            || PutCountersEffectFamily.PrintCounter(put.Counter, put.Count, onSource: false) is null) return false;
        if (put.Who is Affected.Each) return spell.Targets.Count == 0;
        return put.Who is Affected.Target { Slot: 0, JoinedSource: null }
            && spell.Targets is [{ Filter: ZoneSelector { Zone: ZoneType.Battlefield } }];
    }

    private protected override string PartitionOfFrame(SpellDef spell) => "";

    private protected override string Parameters(string partition, SpellDef spell, string words) =>
        spell.Effect is EffectDef.PutCounters { IsSupport: true } ? words
        : (((EffectDef.PutCounters)spell.Effect).Counter == CounterType.Shield ? "shield;" : "")
            + $"{DefinitionLiterals.Number(((EffectDef.PutCounters)spell.Effect).Count)};"
            + words[(words.IndexOf(On, StringComparison.Ordinal) + On.Length)..];

    private protected override string? Instruction(LineReading reading)
    {
        var parameters = reading.Parameters;
        if (parameters.StartsWith(SupportCounters.Prefix, StringComparison.Ordinal)) return parameters;
        var shield = parameters.StartsWith("shield;", StringComparison.Ordinal);
        var counter = shield ? CounterType.Shield : CounterType.PlusOnePlusOne;
        return (shield ? parameters[7..] : parameters).Split(';') is [var number, var recipient]
        && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
        && number == DefinitionLiterals.Number(count)
        && PutCountersEffectFamily.PrintCounter(counter, count, onSource: false) is { } counters
            ? SliceInfo.Lower($"{Verb}{counters}{On}{recipient}") : null;
    }
}
