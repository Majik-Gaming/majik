using System.Collections.Frozen;
using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Reads the backup paragraph of a one-faced creature (#5677, CR 702.165): "Backup N", or several separated by
/// commas, one ability each. The line is this family's only when every line printed below it that is not itself
/// backup is wholly read by a family whose abilities can be granted (the combat keywords and the static keywords);
/// those abilities are <see cref="LineReading.Rest"/>. One line that is not read declines the whole claim, so no
/// card gives part of what it prints. Lines above are never given.
/// </summary>
public sealed class BackupFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "backup";
    private const string First = "Backup ";
    private const string Later = "backup ";

    private static readonly WholeLineFamily[] Grantable = [new CombatKeywordFamily(), new StaticKeywordFamily()];

    // Every name a grantable reading can define.
    internal static readonly FrozenSet<string> GrantableNames = CombatKeywordFamily.Keywords
        .Select(keyword => char.ToUpperInvariant(keyword[0]) + keyword[1..])
        .Concat(StaticKeywordFamily.Names)
        .ToFrozenSet(StringComparer.Ordinal);

    public BackupFamily() : base(FamilyName, "CR 702.165a", "CR 702.165b", "CR 702.165c", "CR 702.165d", "CR 207.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#5677" };

    // The common miss costs one ordinal search, so the pool and the deck gate do not pay for the reading.
    internal static bool MayRead(string text) => text.Contains(First, StringComparison.Ordinal);

    /// <summary>The abilities the backup paragraph <paramref name="paragraph"/> of <paramref name="card"/> gives the
    /// card, one for each instance in printed order, or null when the paragraph is not this family's.</summary>
    internal static Seq<AbilityDef>? FramesOf(CardEntity card, PrintedLine paragraph)
    {
        if (!MayRead(paragraph.Text)) return null;
        var family = new BackupFamily();
        return family.Read(card, paragraph) is { } reading ? family.Define(reading) : null;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !MayRead(text) || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || card.Layout is not (null or "normal") || !LineText.IsA(card, "Creature")) return null;
        var bare = LineText.Bare(text);
        if (Numbers(bare) is not { } numbers) return null;

        var lines = PrintedLines.Of(card);
        string? granted = null;
        for (var i = 1; i < lines.Count; i++)
        {
            if (lines[i].RecordText != bare) continue;
            // Two paragraphs that read alike and give different abilities have no one reading.
            if (!LineText.IsUnconditional(lines[i]) || GrantedBelow(card, lines, i) is not { } suffix
                || granted is not null && granted != suffix) return null;
            granted = suffix;
        }

        return granted is null ? null
            : new LineReading(Name, string.Join(';', numbers.Select(n => n.ToString(CultureInfo.InvariantCulture))),
                Rest: granted);
    }

    // The keywords of the lines below line `at`, joined by ';' in printed order (CR 702.165a: the non-backup abilities
    // printed below this one). Null when one of those lines is not wholly read, or there is none.
    private static string? GrantedBelow(CardEntity card, IReadOnlyList<PrintedLine> lines, int at)
    {
        var granted = new List<string>();
        for (var i = at + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Numbers(line.RecordText) is not null) continue;
            if (!LineText.IsUnconditional(line)) return null;
            Seq<AbilityDef>? abilities = null;
            foreach (var family in Grantable)
            {
                if (family.Read(card, line.RecordText) is not { } reading) continue;
                if (abilities is not null) return null;
                abilities = family.Define(reading);
            }

            if (abilities is not { Count: > 0 } read) return null;
            foreach (var ability in read)
            {
                if (ability is not AbilityDef.Keyword { Value: null } keyword) return null;
                granted.Add(keyword.Name);
            }
        }

        return granted.Count == 0 ? null : string.Join(';', granted);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && Numbers(reading.Parameters.Split(';')) is { } numbers
        && (reading.Rest is null || Keywords(reading.Rest) is not null)
            ? string.Join(", ", numbers.Select((n, i) => (i == 0 ? First : Later) + n.ToString(CultureInfo.InvariantCulture)))
            : null;

    // The abilities granted are the card's, not the citation's: they are read back off the card's own lines.
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation);
        var matches = PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
            .OfType<LineReading>().Where(read => Cite(read) == citation).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null && reading.Rest is { } rest && Keywords(rest) is { } keywords
            // Each instance is the keyword and its trigger.
            ? new Seq<AbilityDef>(Numbers(reading.Parameters.Split(';'))!.SelectMany(n => new AbilityDef[]
                { new AbilityDef.Keyword(EffectDef.Backup.Keyword) { Value = n }, Frame(n, keywords) }))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is AbilityDef.Keyword { Name: EffectDef.Backup.Keyword, Value: int value } && value > 0)
            return new AbilitySourceCall(
                $"WithKeyword({DefinitionLiterals.Literal(EffectDef.Backup.Keyword)}, {DefinitionLiterals.Number(value)})");
        if (ability is not TriggeredAbilityDef { Effect: EffectDef.Backup backup } frame
            || Frame(backup.Count, backup.Abilities) != frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (backup.SourceIn(writer) is not { } effect) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n            {effect},\n"
            + "            Seq.Of(TargetSpec.CreaturePermanent)))",
            [.. writer.Namespaces, "Majik.Core.Targeting"]);
    }

    // CR 702.165a, 603.6a, 603.3d — the whole of one instance.
    private static TriggeredAbilityDef Frame(int count, Seq<AbilityDef> abilities) =>
        new(new TriggerDef.EntersSelf(), new EffectDef.Backup(count, abilities), Seq.Of(TargetSpec.CreaturePermanent));

    private static Seq<AbilityDef>? Keywords(string rest)
    {
        var names = rest.Split(';');
        return names.All(GrantableNames.Contains)
            ? new Seq<AbilityDef>(names.Select(name => (AbilityDef)new AbilityDef.Keyword(name)))
            : null;
    }

    // "Backup 1" or "Backup 1, backup 1, backup 1", each number positive and written as printed.
    private static int[]? Numbers(string line) =>
        line.StartsWith(First, StringComparison.Ordinal) ? Numbers(Values(line.Split(", "))) : null;

    private static string[]? Values(string[] parts)
    {
        for (var i = 0; i < parts.Length; i++)
        {
            var prefix = i == 0 ? First : Later;
            if (!parts[i].StartsWith(prefix, StringComparison.Ordinal)) return null;
            parts[i] = parts[i][prefix.Length..];
        }

        return parts;
    }

    private static int[]? Numbers(string[]? values)
    {
        if (values is null) return null;
        var numbers = new int[values.Length];
        for (var i = 0; i < values.Length; i++)
            if (!int.TryParse(values[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])
                || numbers[i] <= 0 || values[i] != numbers[i].ToString(CultureInfo.InvariantCulture))
                return null;
        return numbers;
    }
}
