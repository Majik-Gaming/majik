using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Put [N] +1/+1 counters on target creature." and "... on target creature you control." as the one paragraph
/// instruction of an instant or sorcery (CR 113.3a, 115.1a, 122.6), an adventurer card's inset read alone (CR 715.3b,
/// 720.3b). The counters are placed all at once, so a replacement applies to them as one event (CR 614.16). The
/// parameters are <c>count;target</c>, the target in its printed words.</summary>
public sealed class PutCountersSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "put-counters-spell";
    private const string AnyCreature = "target creature";
    private const string YouControl = "target creature you control";

    public PutCountersSpellFamily() : base(FamilyName, "CR 113.3a", "CR 115.1a", "CR 122.1a", "CR 122.6", "CR 608.2b",
        "CR 614.16") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348802659" };

    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is not { Faces.Count: 0, Layout: null or "normal" } || !LineText.IsInstantOrSorcery(card)) return null;
        foreach (var target in new[] { AnyCreature, YouControl })
            for (var count = 1; count <= 5; count++)
                if (text == Print(count, target)) return new(Name, $"{count};{target}");
        return null;
    }

    private static string? Print(int count, string target) =>
        PutCountersEffectFamily.PrintCounter(CounterType.PlusOnePlusOne, count, onSource: false) is { } counters
            ? $"Put {counters} on {target}." : null;

    private static (int Count, string Target)? Parts(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && reading.Parameters.Split(';') is [var number, var target]
        && int.TryParse(number, out var count) && count is >= 1 and <= 5 && number == count.ToString()
        && target is AnyCreature or YouControl ? (count, target) : null;

    protected override string? PrintLine(LineReading reading) =>
        Parts(reading) is var (count, target) ? Print(count, target) : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        Parts(reading) is var (count, words) && TargetOf(words) is { } target
            ? SpellFor(target, count) : null;

    private static TargetSpec? TargetOf(string words) =>
        Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new Phrase(words));

    private static SpellDef SpellFor(TargetSpec target, int count) =>
        new(Seq.Of(target), new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, count));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Effect: EffectDef.PutCounters { Count: var count }, Targets: [var target] }
            || spell != SpellFor(target, count)
            || (target != TargetOf(AnyCreature) && target != TargetOf(YouControl))
            || TargetSpecSource.TryWrite(target) is not { } source) return null;
        string[] imports = target == TargetSpec.CreaturePermanent
            ? ["Majik.Core.Counters", "Majik.Core.Targeting"]
            : ["Majik.Core.Cards.Types", "Majik.Core.CardText.Families", "Majik.Core.Counters", "Majik.Core.Targeting",
                .. TargetSpecSource.NamespacesOf(source)];
        return AbilitySourceCall.Needing($"Spell(static targets => targets.Target({source}),\n"
            + $"            new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, {DefinitionLiterals.Number(count)}))",
            imports);
    }
}
