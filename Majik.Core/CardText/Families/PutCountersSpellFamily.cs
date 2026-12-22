using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Put [N] +1/+1 counters on [a target, each of several targets, or each permanent of a group]." as the one
/// paragraph instruction of an instant or sorcery, an adventurer card's inset read alone (CR 113.3a, 115.1a, 122.6, 715.3b,
/// 720.3b). A group is picked as the spell resolves and is not a target (CR 608.2c); each target is checked then, and an
/// illegal one gets nothing (CR 608.2b). Each permanent gets its counters as one placement, so a replacement applies to
/// them once for that permanent (CR 614.16). The parameters are <c>count;recipient</c>, the recipient in its printed
/// words.</summary>
public sealed class PutCountersSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "put-counters-spell";
    private const string Head = "Put ";
    private const string On = " on ";

    public PutCountersSpellFamily() : base(FamilyName, "CR 113.3a", "CR 115.1a", "CR 122.1a", "CR 122.6", "CR 608.2b",
        "CR 608.2c", "CR 614.16") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447" };

    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        // Keep catalog misses out of the grammar.
        if (!text.StartsWith(Head, StringComparison.Ordinal) || !text.Contains("+1/+1 counter", StringComparison.Ordinal)
            || card is not { Faces.Count: 0, Layout: null or "normal" } || !LineText.IsInstantOrSorcery(card)
            || ReadSpell(text) is not var (spell, count, recipient) || spell is null) return null;
        return new(Name, $"{count};{recipient}");
    }

    // The sentence's one instruction, read whole and rendered back, so no word of it is dropped.
    private static (SpellDef Spell, int Count, string Recipient)? ReadSpell(string text)
    {
        if (!text.StartsWith(Head, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var on = text.IndexOf(On, StringComparison.Ordinal);
        if (on < 0) return null;
        var session = Grammar.Engine.Start();
        var words = SliceInfo.Lower(text[..^1]);
        if (session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(words)) is not { } put
            || !IsSpellPlacement(put, session.Targets)
            || session.Render(NodeKind.Effect, put) != words) return null;
        return (new SpellDef(new Seq<TargetSpec>(session.Targets), put), put.Count, text[(on + On.Length)..^1]);
    }

    // +1/+1 counters on a battlefield target in the first slot, or on a group. A player takes no counter here.
    private static bool IsSpellPlacement(EffectDef.PutCounters put, IReadOnlyList<TargetSpec> targets)
    {
        if (put.Counter != CounterType.PlusOnePlusOne) return false;
        if (put.Who is Affected.Each) return targets.Count == 0;
        return put.Who is Affected.Target { Slot: 0, JoinedSource: null }
            && targets is [{ Filter: ZoneSelector { Zone: ZoneType.Battlefield } }];
    }

    private static (int Count, SpellDef Spell)? Parts(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || reading.Parameters.Split(';') is not [var number, var recipient]
            || !int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out var count) || number != DefinitionLiterals.Number(count)
            || Print(count, recipient) is not { } line
            || ReadSpell(line) is not var (spell, _, _)) return null;
        return (count, spell);
    }

    private static string? Print(int count, string recipient) =>
        PutCountersEffectFamily.PrintCounter(CounterType.PlusOnePlusOne, count, onSource: false) is { } counters
            ? $"{Head}{counters}{On}{recipient}." : null;

    protected override string? PrintLine(LineReading reading) =>
        Parts(reading) is var (count, _) ? Print(count, reading.Parameters.Split(';')[1]) : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        Parts(reading) is var (_, spell) && AbilitySource(spell) is not null ? spell : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell.Effect is EffectDef.PutCounters put && IsSpellPlacement(put, spell.Targets)
            && PutCountersEffectFamily.PrintCounter(put.Counter, put.Count, onSource: false) is not null
            ? AbilitySource(spell) : null;

    private static AbilitySourceCall? AbilitySource(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.PutCounters put) return null;
        var writer = new DefinitionSourceWriter(string.Empty);
        if (put.SourceIn(writer) is not { } effect) return null;
        if (spell.Targets is not [var target])
            return AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces]);
        if (TargetSpecSource.TryWrite(target) is not { } source) return null;
        string[] imports = target == TargetSpec.CreaturePermanent
            ? ["Majik.Core.Targeting", .. writer.Namespaces]
            : ["Majik.Core.Cards.Types", "Majik.Core.CardText.Families", "Majik.Core.Targeting",
                .. writer.Namespaces, .. TargetSpecSource.NamespacesOf(source)];
        return AbilitySourceCall.Needing($"Spell(static targets => targets.Target({source}),\n            {effect})", imports);
    }
}
