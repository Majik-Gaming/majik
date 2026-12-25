using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// CR 717. The generated definition of a Class: the whole ordered sections <see cref="PrintedClassAndCaseFaces"/> reads,
/// never a flat list of lines, since a level bar owns the lines under it. The generator writes a Class only when every
/// printed line is one of the ability records below and this writer spells each, so a Class with an unread, duplicate or
/// detached line has no file. No line family claims these lines: each is proved by its own games (the done record).
/// </summary>
internal sealed class ClassSectionSource : IAbilitySourceWriter
{
    /// <summary>The name of the reading of a section ability: it cites no family.</summary>
    internal const string Reading = "class-section";

    /// <summary>The top abilities of a Class, each as the line it begins on; empty, with the reasons added, when the Class
    /// is not read whole or a record of it has no spelling.</summary>
    internal static List<GeneratedLine> Lines(CardEntity row, List<string> reasons)
    {
        var none = new List<GeneratedLine>();
        if (!PrintedLines.IsClass(row.TypeLine))
        {
            reasons.Add("a card of the class layout is not a Class");
            return none;
        }
        var printed = new CardDefinition(row.Name, Layout.Class,
            Seq.Of(new FaceDef(SeedFaces.Printed(SeedFaces.RowFace(row)), default)));
        Seq<AbilityDef> read;
        try
        {
            read = PrintedClassAndCaseFaces.Read(printed).Faces[0].Abilities;
        }
        catch (NotSupportedException e)
        {
            reasons.Add(e.Message);
            return none;
        }

        var frames = read.OfType<FrameDef>().ToList();
        var nested = frames.OfType<ClassLevelDef>().SelectMany(bar => bar.Abilities).ToList();
        var numbers = frames.Concat(nested).Select(f => f.SourceParagraph?.Number ?? 0).Order();
        var lines = PrintedLines.Of(row).Where(l => l.Number > 0).ToList();
        foreach (var line in frames.Concat(nested).OfType<UnreadSectionLineDef>())
            reasons.Add($"line {line.SourceParagraph?.Number} is not read whole in its Class section");
        if (frames.Count != read.Count || !numbers.SequenceEqual(lines.Select(l => l.Number))
            || !frames.OfType<ClassLevelDef>().Select((bar, i) => bar.Level == i + 2).All(inOrder => inOrder))
            reasons.Add("its Class sections do not hold each printed line once, with its levels in order");
        if (reasons.Count > 0) return none;

        var writer = new DefinitionSourceWriter(row.Name);
        foreach (var frame in frames)
            if (frame.SourceIn(writer) is null)
                reasons.Add($"line {frame.SourceParagraph!.Value.Number}: its Class ability has no definition form");
        if (reasons.Count > 0) return none;

        return [.. frames.Select(frame => new GeneratedLine(frame.SourceParagraph!.Value.Number,
            new LineReading(Reading, "", null), Reading, Seq.Of<AbilityDef>(Unsourced(frame))))];
    }

    // A generated file holds no printed words of the card, so its records hold no source paragraph.
    private static FrameDef Unsourced(FrameDef frame) => frame is ClassLevelDef bar
        ? new ClassLevelDef(bar.Level, bar.Cost, new Seq<FrameDef>(bar.Abilities.Select(Unsourced)))
        : frame with { SourceParagraph = null };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        // The entry trigger above the bars is written by the family that writes its kind.
        if (ability is not ClassLevelDef bar) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return bar.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces.Union(["Majik.Core.Definitions"])])
            : null;
    }
}
