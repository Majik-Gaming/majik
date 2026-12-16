using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed mana activation that gives its source a keyword until cleanup
/// (CR 602.2, 400.7, 611.2c, 613.1f, 514.2).</summary>
/// <remarks>
/// The family reads a single unconditional creature paragraph on its own face for the fixed keywords of <see cref="Keywords"/>.
/// Islandwalk and mountainwalk retain their land type (CR 702.14). Protection from red installs an ability object (CR 702.16).
/// A keyword that needs a value, choice or cost is outside the family.
/// The definition uses <c>EffectDef.Grant</c> on <c>Affected.ThisObject</c>. The writer prints the activation label from that frame.
/// </remarks>
public sealed class SelfKeywordGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string Marker = "keyword-marker";
    public const string ProtectionObject = "protection-ability-object";
    internal const string RedProtection = KeywordNames.ProtectionPrefix + "red";
    private const string Duration = " " + UntilEndOfTurnFamily.Words + ".";
    internal static ImmutableArray<string> Keywords { get; } =
    [
        "Deathtouch", "Flying", "First strike", "Double strike", "Reach", "Menace", "Vigilance", "Haste", "Trample", "Lifelink",
        "Shroud", "Hexproof", "Indestructible", "Shadow", "Fear", "Islandwalk", "Mountainwalk", "Infect", RedProtection,
    ];
    private static readonly ImmutableArray<string> KeywordEndings =
        [.. Keywords.Select(keyword => $" gains {keyword.ToLowerInvariant()}")];

    public SelfKeywordGrantFamily() : base("self-keyword-grant",
        "CR 602.2", "CR 201.5", "CR 400.7", "CR 611.2c", "CR 613.1f", "CR 514.2", "CR 702.2", "CR 702.4", "CR 702.7", "CR 702.9",
        "CR 613.7", "CR 702.10", "CR 702.11", "CR 702.12", "CR 702.14", "CR 702.15", "CR 702.16", "CR 702.17", "CR 702.18",
        "CR 702.19", "CR 702.20", "CR 702.28", "CR 702.36", "CR 702.90", "CR 702.111") =>
        Info = Info with { Item = "Majik-Gaming/majik#6100", Form = ProofForm.Scenarios, Partitions = [Marker, ProtectionObject] };

    private static bool Candidate(string text) => text.Contains(':')
        && text.Contains(" gains ", StringComparison.Ordinal) && text.Contains(Duration, StringComparison.Ordinal);

    private static bool HasKnownEnding(string line)
    {
        if (!line.EndsWith(Duration, StringComparison.Ordinal)) return false;
        var effect = line.AsSpan(0, line.Length - Duration.Length);
        foreach (var ending in KeywordEndings)
            if (effect.EndsWith(ending, StringComparison.Ordinal)) return true;
        return false;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !Candidate(text)) return null;
        var bare = LineText.Bare(text);
        if (LineText.UnconditionalParagraph(card, bare) is not { } paragraph || LineText.FaceEntity(card, paragraph.Face) is not { } host)
            return null;

        return ReadFrame(host, paragraph.Text, out var grant) is not null ? grant.Reading(Name, paragraph.Face) : null;
    }

    /// <summary>The ability a card prints, on a card that is not built from that line (a named-card factory): the same typed frame
    /// as the reader's, bound to <paramref name="card"/>. <paramref name="self"/> is what the printed line calls the card (CR 201.5).</summary>
    internal static ActivatedAbility Printed(ICard card, Player owner, string cost, string keyword, string self)
    {
        if (!Keywords.Contains(keyword) || !ManaCostFamily.IsFixedCost(cost) || !IsPrintedReference(self))
            throw new ArgumentException($"{cost}: {self} gains {keyword} is not a line this family reads.");
        return new Grant(cost, self, keyword).Frame().Bind(card, owner);
    }

    // The binder already has a single face and has checked its paragraph boundaries.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, string line) => ReadFrame(card, line, out _);

    private static ActivatedAbilityDef? ReadFrame(CardEntity card, string line, out Grant grant)
    {
        grant = default;
        if (!line.StartsWith('{') || !HasKnownEnding(line) || !LineText.IsA(card, "Creature")) return null;
        var colon = line.IndexOf(':');
        if (colon < 0 || !ManaCostFamily.IsFixedCost(line[..colon])) return null;
        var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _);
        if (frame is null || Match(frame) is not { } match || Render(frame) != line) return null;
        grant = match;
        return frame;
    }

    private Grant? FromReading(LineReading reading) =>
        reading.Family == Name && IsPrintedReference(reading.Self) && (reading.Rest is null || IsPrintedReference(reading.Rest))
        && reading.Parameters?.Split(';') is [var cost, var keyword] && cost.EndsWith('}')
        && Keywords.Contains(keyword) && ManaCostFamily.IsFixedCost(cost)
            ? new Grant(cost, reading.Self!, keyword)
            : null;

    protected override string? PrintLine(LineReading reading)
    {
        if (FromReading(reading) is not { } grant) return null;
        var line = Render(grant.Frame());
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    public override LineReading? Uncite(string citation, CardEntity? card = null) =>
        card is null || !citation.StartsWith("family:self-keyword-grant(", StringComparison.Ordinal) ? null
            : PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
                .Where(reading => reading is not null && Cite(reading) == citation).Distinct().Take(2).ToArray() is [var only]
                ? only : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FromReading(reading) is { } grant ? Seq.Of<AbilityDef>(grant.Frame()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || Match(frame) is not { } grant) return null;
        var source = grant.Self == Affected.ThisObject.ThisCreature.PrintedReference
            ? "Affected.ThisObject.ThisCreature"
            : $"new Affected.ThisObject({DefinitionLiterals.SelfReference(grant.Self, cardName)})";
        return new AbilitySourceCall($"Activated(static c => c.Mana({DefinitionLiterals.Literal(grant.Cost)}), "
            + $"static t => {{ }}, EffectDef.Grant({source}, {DefinitionLiterals.Literal(grant.Keyword)}))");
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Match(frame) is not null ? Render(frame) : null;

    private static string Render(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private static bool IsPrintedReference(string? text) => !string.IsNullOrWhiteSpace(text)
        && text == text.Trim() && !text.Contains(SelfReference.Mark, StringComparison.Ordinal)
        && text.AsSpan().IndexOfAny("\r\n:\"“”") < 0;

    private static Grant? Match(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                Costs: [CostDef.Mana mana],
                Effect: EffectDef.GrantKeywords
                {
                    Who: Affected.ThisObject { PrintedReference: { } self },
                    Keywords: [{ Name: var keyword, Value: null }],
                },
            } || !Keywords.Contains(keyword) || !IsPrintedReference(self) || !mana.Cost.EndsWith('}')
            || !ManaCostFamily.IsFixedCost(mana.Cost)) return null;
        var grant = new Grant(mana.Cost, self, keyword);
        return frame == grant.Frame() ? grant : null;
    }

    private readonly record struct Grant(string Cost, string Self, string Keyword)
    {
        public LineReading Reading(string family, string? face) => new(family, $"{Cost};{Keyword}", Self, face);

        public ActivatedAbilityDef Frame() => new(Seq.Of<CostDef>(new CostDef.Mana(Cost)), default,
            EffectDef.Grant(new Affected.ThisObject(Self), Keyword), TimingDef.AnyTime);
    }
}
