using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Costs;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A spell paragraph that is one instruction with no older family of its own, read by <see cref="SpellLineFamily"/> through a
/// closed list of rows (<see cref="SpellInstructionRow"/>): an instruction in no row is refused. A new instruction of a spell
/// is a row here, never a family. It also writes the spell that several paragraphs make (<see cref="SpellParagraphs"/>).
/// The citation is <c>partition;words</c>, the partition being the row.
/// </summary>
public sealed class InstructionSpellFamily : SpellLineFamily, IKickedSpellWriter
{
    public const string FamilyName = "spell-instruction";

    public InstructionSpellFamily() : base(FamilyName, "CR 107.3a", "CR 113.3a", "CR 121.1", "CR 121.2", "CR 601.2b",
        "CR 608.2c", "CR 608.2d",
        "CR 701.9a", "CR 702.26") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352971581",
        Form = ProofForm.Scenarios,
        Partitions = [.. SpellInstructionRow.All.Select(row => row.Id).Union(InstructionRows.Partitions(InstructionHost.Spell))],
        Exclusions = [new(Scenario.Replacement, PhaseOutEffectFamily.NoReplacement, "phase-out")],
    };

    // "Draw a card for each creature you control" beside its ferocious gain is that family's, with its own count record. The
    // other's cast line, with the draw paragraph before it, is its own (CR 608.2c). The last two print the older
    // until-end-of-turn spells, which the turn-change row leaves to them.
    private static readonly IReadOnlyList<WholeLineFamily> Narrower =
        [new OrderedCreatureDrawLifeGainFamily(), new OrderedPowerDrawHandCastFamily(), new TargetCreatureGetsFamily(),
            new PumpUntilEndOfTurnFamily(), new GroupDamageFamily(), new InvestigateFamily(), new ProliferateFamily(), new PredefinedTokenFamily()];

    private readonly DestroyTargetFamily _splitDestroy = new();

    private protected override IReadOnlyList<WholeLineFamily> Earlier => Narrower;
    internal override bool ReadsOrdinarySplitSpells => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null && _splitDestroy.Read(card, printed) is not null) return null;
        if (base.ReadPrintedLine(printed, card, text) is { } alone)
        {
            // CR 608.2h: the damaged or changed object cannot supply the value from a separate cost paragraph.
            if (text.Contains(ObjectAmountWords.SacrificedCreaturePower, StringComparison.Ordinal)
                && (AdditionalCostSentence.Find(card.OracleText) is not { } cost
                    || !ObjectAmountCosts.PaysOneCreature(CastCostRows.ReadRequired(cost)))) return null;
            // "The exiled card" is the creature card a separate cost paragraph exiles, and no other (CR 118.8, 608.2h).
            if (text.Contains(DamageRow.ExiledPower, StringComparison.Ordinal)
                && (AdditionalCostSentence.Find(card.OracleText) is not { } exile
                    || CastCostRows.ReadRequired(exile) is not [CostDef.ExileGraveyardCards
                        { Count: 1, Type: Cards.Types.CardType.Creature, OrType: null, Other: false }])) return null;
            return alone;
        }
        if (printed.Number != 2 || printed.Face is not null || !text.Contains(" instead", StringComparison.Ordinal)
            || !LineText.HasOneFace(card) || card.Faces.Count > 0
            || !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
            || PrintedLines.Of(card) is not [_, var first, _]) return null;
        var words = first.Text.TrimEnd('.') + ConditionedSpellRow.BasisSeparator + printed.Text.TrimEnd('.');
        return new ConditionedSpellRow().ReadSpell(words, card) is { } read
            ? new LineReading(Name, $"{ConditionedSpellRow.Name};{words}", read.Self)
                { NamedSource = NamedQualityWords.SourceFor(words, card) } : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        var line = base.PrintLine(reading);
        var separator = line?.IndexOf(ConditionedSpellRow.BasisSeparator, StringComparison.Ordinal) ?? -1;
        return separator < 0 ? line : line![(separator + ConditionedSpellRow.BasisSeparator.Length)..];
    }

    /// <summary>The partition of a reading: its row.</summary>
    public static string PartitionOf(LineReading reading) => Head(reading);

    // Whether the turn-change row is the one row that could read the paragraph.
    internal static bool OnlyTurnChange(string paragraph)
    {
        var turnChange = false;
        foreach (var row in SpellInstructionRow.All)
        {
            if (!row.Candidate(paragraph)) continue;
            if (row.Id != "turn-change") return false;
            turnChange = true;
        }

        return turnChange;
    }

    private protected override bool Candidate(string paragraph)
    {
        foreach (var row in SpellInstructionRow.All)
            if (row.Candidate(paragraph)) return true;
        return InstructionRows.MayRead(paragraph, InstructionHost.Spell);
    }

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar)
    {
        foreach (var row in SpellInstructionRow.All)
            if (row.Read(words, grammar) is { } effect) return effect;
        return InstructionRows.Read(words, grammar, InstructionHost.Spell, TriggerOffer.Source);
    }

    private protected override (SpellDef Spell, string? Self)? ReadWhole(string words, CardEntity face)
    {
        foreach (var row in SpellInstructionRow.All)
            if (row.ReadSpell(words, face) is { } read) return read;
        return null;
    }

    // Only a row that takes the dependent clause together with its instruction may read it.
    private protected override bool ReadsLeaning(string paragraph)
    {
        if (ParleyRow.IsSpell(paragraph) || LookAndTakePhrase.HasFallback(paragraph)
            || MillThenTakeRow.NamesOwnMill(paragraph)
            || PlayersDiscardRow.ReadsCountedSpell(paragraph)) return true;
        foreach (var row in SpellInstructionRow.All)
            if (row.ReadsLeaning(paragraph)) return true;
        // These references name cards, a choice or the two ends of a redirected hit within this same printed paragraph
        // (CR 608.2c, 614.9).
        return DamageRedirectWords.IsCandidate(paragraph)
            || InstructionRows.MayRead(paragraph, InstructionHost.Spell)
            && (TopManyPhrase.Read(paragraph.TrimEnd('.')) is not null
                || TopBattlefieldPhrase.Read(paragraph.TrimEnd('.'), TriggerAmountKind.None) is not null);
    }

    private static SpellInstructionRow? RowOf(SpellDef spell, out bool ambiguous)
    {
        SpellInstructionRow? found = null;
        ambiguous = false;
        foreach (var row in SpellInstructionRow.All)
        {
            if (row.ReadsKicked != (spell.Kicked is not null) || !row.Accepts(spell)) continue;
            if (found is not null)
            {
                ambiguous = true;
                return null;
            }
            found = row;
        }
        return found;
    }

    private static TriggerInstructionRow? Exposed(SpellDef spell) => spell.Kicked is null
        ? InstructionRows.Of(spell.Effect, spell.Targets, InstructionHost.Spell, TriggerOffer.Source) : null;

    private protected override bool Accepts(SpellDef spell) => RowOf(spell, out var ambiguous) is not null || !ambiguous && Exposed(spell) is not null;

    internal override bool ReferencesStayInParagraph(SpellDef spell) =>
        spell.Effect is EffectDef.MillThenTake || RowOf(spell, out _)?.ReferencesStayInParagraph == true;

    private protected override string PartitionOfFrame(SpellDef spell) => RowOf(spell, out _)?.Id ?? Exposed(spell)!.Id;

    private protected override string? SelfIn(SpellDef spell, string words) =>
        spell.Effect is EffectDef.DivideDamage
            ? SpellInstructionRows.FixedDividedDamageSpellRow.SourceName(words)
        : RowOf(spell, out _) is UnpreventableHitSpellRow ? SourceDamagePhrase.Read(words)?.Source
        : base.SelfIn(spell, words);

    private protected override string? Render(SpellDef spell, string self) =>
        RowOf(spell, out var ambiguous) is { } row ? row.Render(spell, self) ?? base.Render(spell, self)
        : !ambiguous && Exposed(spell) is { } exposed ? RenderExposed(spell, self, exposed) : null;

    private string? RenderExposed(SpellDef spell, string self, TriggerInstructionRow row)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets(spell.Targets);
        return row.Render(spell.Effect, session) ?? (base.Render(spell, self) is { } words ? SliceInfo.Lower(words) : null);
    }

    private protected override bool Says(SpellDef spell, string self, string words) =>
        spell.Kicked is not null || base.Says(spell, self, RowOf(spell, out _) is { } row ? row.Canonical(words)
            : spell.Effect is EffectDef.RedirectDamage ? words.TrimEnd() : words);

    private protected override bool Writes(SpellDef spell, string cardName) =>
        // These clauses read back from the printed paragraphs. The spell record keeps the instructions, not the
        // original placement of the condition or the pronouns that refer to the first paragraph's target.
        spell.Kicked is not null || spell.Effect is EffectDef.Conditional or EffectDef.InsteadIf
            ? Accepts(spell) : SpellParagraphs.IsComposed(spell) || base.Writes(spell, cardName);
}
