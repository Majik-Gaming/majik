using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 608.2b–c: take a creature, untap it and grant haste in order, on the original target slot.</summary>
internal sealed class BorrowCreatureSpellRow : SpellInstructionRow
{
    private const string Prefix = "gain control of ";
    private const string DurationWords = " until end of turn";
    private const string UntapIt = ". Untap it. ";
    private const string UntapCreature = ". Untap that creature. ";
    private static readonly DurationDef UntilCleanup = DurationDef.UntilEndOfTurn;
    private static readonly Affected.Target Chosen = new(0);

    internal override string Id => "borrow-creature";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Gain control of target creature ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var end = text.IndexOf(DurationWords, Prefix.Length, StringComparison.Ordinal);
        if (end < 0 || !NamesCreature(text[Prefix.Length..end])) return null;
        var tail = text[(end + DurationWords.Length)..];
        var untap = tail.StartsWith(UntapIt, StringComparison.Ordinal) ? UntapIt
            : tail.StartsWith(UntapCreature, StringComparison.Ordinal) ? UntapCreature : null;
        if (untap is null) return null;
        var rider = Riders.FirstOrDefault(row => tail.AsSpan(untap.Length).SequenceEqual(row.Words)).Effect;
        if (rider is null) return null;
        if (GainControlRow.ReadControl(words with { Text = text[..(end + DurationWords.Length)] }, grammar)
                is not { Who: Affected.Target who } control) return null;
        return new EffectDef.Instructions(Seq.Of<EffectDef>(
            control,
            new EffectDef.Untap(who),
            rider.ChangeAbout(who)))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence, EffectDef.StepJoin.Sentence),
            Subjects = untap == UntapIt ? default : Seq.Of(EffectDef.StepSubject.Usual,
                EffectDef.StepSubject.Named, EffectDef.StepSubject.Usual),
        };
    }

    private static bool NamesCreature(string words) => words is "target creature" or "target creature an opponent controls";

    private static EffectDef.GrantKeywords Grants(params string[] names) =>
        new(Chosen, new Seq<AbilityDef.Keyword>(names.Select(name => new AbilityDef.Keyword(name))), UntilCleanup);

    private static EffectDef Pump(QuantityDef power, bool durationFirst = false) => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.ModifyPt(Chosen, power, new QuantityDef.Fixed(0), UntilCleanup) { DurationFirst = durationFirst },
        Grants("Haste") with { DurationFirst = durationFirst }));

    private static readonly (string Words, EffectDef Effect)[] Riders =
    [
        ("It gains haste until end of turn", Grants("Haste")),
        ("It gains haste and menace until end of turn", Grants("Haste", "Menace")),
        ("It gains trample and haste until end of turn", Grants("Trample", "Haste")),
        ("It gets +2/+0 and gains haste until end of turn", Pump(new QuantityDef.Fixed(2))),
        ("Until end of turn, it gets +2/+0 and gains haste", Pump(new QuantityDef.Fixed(2), durationFirst: true)),
        ("It gets +X/+0 and gains haste until end of turn", Pump(QuantityDef.AnnouncedX)),
    ];

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell is not
            {
                Targets: [{ Min: 1, Max: 1 } target],
                Effect: EffectDef.Instructions
                {
                    Steps: [EffectDef.GainControl { TargetSlot: 0 } control, EffectDef.Untap { Who: var who }, var rider],
                    Joins: [EffectDef.StepJoin.Sentence, EffectDef.StepJoin.Sentence],
                } steps,
            } || control.Duration != UntilCleanup || who != Chosen) return null;
        var noun = TargetPhraseFamily.Print(target);
        if (!NamesCreature(noun)) return null;
        var untap = steps.Subjects.Count == 0 ? UntapIt
            : steps.Subjects is [EffectDef.StepSubject.Usual, EffectDef.StepSubject.Named, EffectDef.StepSubject.Usual]
                ? UntapCreature : null;
        var ending = Riders.FirstOrDefault(row => row.Effect == rider).Words;
        return untap is null || ending is null ? null : Prefix + noun + DurationWords + untap + ending;
    }
}
