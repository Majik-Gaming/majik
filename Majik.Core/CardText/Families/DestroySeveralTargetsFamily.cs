using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Destroy target [type], …, and target [type]" as a spell's one ordinary paragraph.
/// Each printed occurrence has its own required slot, and the legal picks are destroyed together
/// (CR 115.3, 601.2c, 608.2b, 608.2f, 701.8).</summary>
public sealed class DestroySeveralTargetsFamily()
    : WholeLineFamily(FamilyName, "CR 115.3", "CR 601.2c", "CR 608.2b", "CR 608.2f", "CR 701.8"),
        IAbilitySourceWriter
{
    public const string FamilyName = "destroy-several-targets";
    private const string Destroy = "Destroy ";
    private const string Target = "target ";

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Destroy + Target, StringComparison.Ordinal) || card is not { Faces.Count: 0 })
            return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith('.') || !LineText.IsInstantOrSorcery(card)
            || LineText.UnconditionalParagraph(card, bare) is not { Face: null }) return null;

        var phrases = bare[Destroy.Length..^1].Replace(", and ", ", ", StringComparison.Ordinal)
            .Replace(" and ", ", ", StringComparison.Ordinal).Split(", ");
        if (phrases.Length < 2 || phrases.Any(phrase => !phrase.StartsWith(Target, StringComparison.Ordinal))) return null;
        var reading = new LineReading(Name, string.Join(';', phrases.Select(phrase => phrase[Target.Length..])));
        return PrintLine(reading) == bare ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (DefineSpell(reading) is not { } spell) return null;
        var phrases = spell.Targets.Select(TargetPhraseFamily.Print).ToArray();
        return Destroy + (phrases.Length == 2 ? $"{phrases[0]} and {phrases[1]}"
            : string.Join(", ", phrases[..^1]) + ", and " + phrases[^1]) + ".";
    }

    internal override string? PrintSpell(SpellDef spell, string self)
    {
        if (spell.Targets.Count < 2 || !spell.Targets.All(SimpleType) || spell != SpellFor(spell.Targets)) return null;
        var kinds = spell.Targets.Select(target => TargetPhraseFamily.Print(target)[Target.Length..]);
        return PrintLine(new LineReading(Name, string.Join(';', kinds)));
    }

    public override SpellDef? DefineSpell(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        var kinds = reading.Parameters.Split(';');
        if (kinds.Length < 2) return null;
        var grammar = Grammar.Engine.Start();
        var targets = new List<TargetSpec>(kinds.Length);
        foreach (var kind in kinds)
        {
            if (grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(Target + kind)) is not { } spec
                || !SimpleType(spec) || TargetPhraseFamily.Print(spec) != Target + kind) return null;
            targets.Add(spec);
        }
        return SpellFor(new Seq<TargetSpec>(targets));
    }

    private static bool SimpleType(TargetSpec spec) => spec is
    {
        Min: 1, Max: 1,
        Rules: { NotItsSource: false, DistinctFromRequest: null, ControlledByRequest: null },
        Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: ObjectFilter.HasCardType },
    };

    private static SpellDef SpellFor(Seq<TargetSpec> targets) =>
        new(targets, new EffectDef.Destroy(new Affected.TargetGroup(new Seq<int>(Enumerable.Range(0, targets.Count)))));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets.Count < 2 || !spell.Targets.All(SimpleType) || spell != SpellFor(spell.Targets)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var lines = new List<string>(spell.Targets.Count);
        foreach (var target in spell.Targets)
        {
            if (TargetSpecSource.TryWrite(target, writer) is not { } typed) return null;
            lines.Add($"            targets.Target({typed});");
        }
        if (spell.Effect.SourceIn(writer) is not { } effect) return null;
        writer.Namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting"]);
        return AbilitySourceCall.Needing("Spell(static targets =>\n        {\n" + string.Join('\n', lines)
            + $"\n        }},\n            {effect})", [.. writer.Namespaces]);
    }
}
