using System.Collections.Immutable;
using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>One paragraph of an instant or sorcery dealing damage to one target (CR 115.1a, 115.4). The amount is a number,
/// or the X its caster announces where the mana cost has {X} (CR 601.2b). The recipients are a closed list
/// (<see cref="Recipients"/>): a creature, perhaps narrowed (attacking or blocking: CR 506.4, 508.1k, 509.1g), a creature or
/// planeswalker, a player or an opponent each with a planeswalker, and "any target" with X only
/// (<see cref="DamageToAnyTargetFamily"/> reads that with a number). Its controller chooses the target while casting
/// (CR 601.2c). If the target is still legal (CR 608.2b), the spell deals the damage through the shared replacement and
/// prevention path (CR 120.2, 120.4b). The other paragraphs and faces each need their own proof. The generator refuses
/// layouts and spell instructions it cannot compose.</summary>
/// <remarks>
/// The caster may choose a creature of any controller. A paragraph beside another instruction, or on a card of several faces,
/// is read too; every other line still needs its own proof (#6121). A narrower wording this list does not name, a second
/// target, a division, a second sentence and a condition are all refused.
/// </remarks>
public sealed class TargetedDamageFamily : SpellLineFamily
{
    public const string FamilyName = "targeted-damage";
    private const string Spell = SpellFrame;
    internal const string Creature = "creature";
    internal const string CombatCreature = "attacking-or-blocking-creature";
    internal const string AnyTargetKind = "any-target";
    internal static readonly TargetSpec AttackingOrBlockingCreature = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents((ObjectFilter.Attacking | new ObjectFilter.Blocking()) & ObjectFilter.Is(CardType.Creature)),
        1, 1, new TargetRules()));

    /// <summary>The creature and planeswalker spell partition.</summary>
    public const string SpellFrame = "spell";
    /// <summary>The spell partition for a creature in combat (#6487).</summary>
    public const string CombatSpellPartition = "combat-creature-spell";
    /// <summary>The spell partition for a target that may be a player.</summary>
    public const string PlayerSpellPartition = "player-spell";
    /// <summary>The spell partition for an amount of X.</summary>
    public const string AnnouncedXPartition = "announced-x-spell";

    /// <summary>One recipient the family reads: the word its citation uses, the printed phrase and the requirement.</summary>
    internal sealed record Recipient(string Kind, string Phrase, TargetSpec Target)
    {
        internal bool MayBeAPlayer => Kind is AnyTargetKind || Kind.Contains("player", StringComparison.Ordinal)
            || Kind.Contains("opponent", StringComparison.Ordinal);
    }

    internal static readonly ImmutableArray<Recipient> Recipients =
    [
        new(Creature, "target creature", TargetSpec.CreaturePermanent),
        new(CombatCreature, "target attacking or blocking creature", AttackingOrBlockingCreature),
        Narrowed("creature-or-planeswalker", "target creature or planeswalker"),
        Narrowed("creature-with-flying", "target creature with flying"),
        Narrowed("creature-without-flying", "target creature without flying"),
        Narrowed("nonred-creature", "target nonred creature"),
        Narrowed("nonwhite-creature", "target nonwhite creature"),
        Narrowed("white-or-blue-creature", "target white or blue creature"),
        Narrowed("player-or-planeswalker", "target player or planeswalker"),
        Narrowed("opponent-or-planeswalker", "target opponent or planeswalker"),
        new(AnyTargetKind, "any target", TargetSpec.AnyTarget()),
    ];

    private static Recipient Narrowed(string kind, string phrase) =>
        new(kind, phrase, new TargetPhraseFamily().Read(new Phrase(phrase), Grammar.Engine.Start())
            ?? throw new InvalidOperationException($"The target phrase '{phrase}' is not read."));

    public TargetedDamageFamily() : base(FamilyName, "CR 115.1a", "CR 115.4", "CR 120.2", "CR 120.3e", "CR 120.4b", "CR 601.2b",
        "CR 601.2c", "CR 608.2b", "CR 707.10") =>
        Info = Info with
        {
            Item = "Majik-Gaming/majik#6121", Form = ProofForm.Scenarios,
            Partitions = [SpellFrame, CombatSpellPartition, PlayerSpellPartition, AnnouncedXPartition],
        };

    private protected override bool Candidate(string paragraph) =>
        paragraph.Contains(" damage to ", StringComparison.Ordinal);

    // CR 201.5, 712.8: a paragraph of one face of a card of several is read against that face alone.
    private protected override CardEntity? FaceOf(PrintedLine printed, CardEntity card)
    {
        if (printed.Face is not { } label) return base.FaceOf(printed, card);
        return card.Faces.Where(f => f.Name == label).Take(2).ToArray() is [var face]
            ? new CardEntity { Name = face.Name, TypeLine = face.TypeLine ?? "", ManaCost = face.ManaCost }
            : null;
    }

    // The source keeps its own capitals, and so does the paragraph.
    private protected override string Words(string paragraph) => paragraph[..^1];

    private protected override string Paragraph(string words) => words + ".";

    // "<source> deals <amount> damage to <recipient>": the three parts of the words, or null.
    private static (string Source, string Amount, Recipient Recipient)? PartsOf(string words)
    {
        var text = words + ".";
        foreach (var recipient in Recipients)
            if (FixedDamagePhrase.Read(text, recipient.Phrase, announcedX: true) is var (source, amount))
                return (source, amount, recipient);
        return null;
    }

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        PartsOf(words.Text) is var (source, amount, recipient) && IsLineFragment(source) && AmountOf(amount) is { } quantity
            ? new EffectDef.DealDamage(new Affected.Target(grammar.DeclareTarget(recipient.Target)), quantity)
            : null;

    // A number with no leading zero, or the X.
    private static QuantityDef? AmountOf(string amount) =>
        amount == FixedDamagePhrase.AnnouncedX ? QuantityDef.AnnouncedX
        : int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number > 0 && amount == DefinitionLiterals.Number(number) ? new QuantityDef.Fixed(number)
        : null;

    private static Recipient? RecipientOf(SpellDef spell) =>
        spell.Targets is [var target] ? Recipients.FirstOrDefault(r => r.Target == target) : null;

    // "any target" with a number is the any-target family's.
    private protected override bool Accepts(SpellDef spell) =>
        spell.Effect is EffectDef.DealDamage damage && RecipientOf(spell) is { } recipient
        && (damage.Amount == QuantityDef.AnnouncedX
            || damage.Amount is QuantityDef.Fixed { Value: > 0 } && recipient.Kind != AnyTargetKind)
        && spell == new SpellDef(spell.Targets,
            new EffectDef.DealDamage(new Affected.Target(0), damage.Amount));

    private protected override string PartitionOfFrame(SpellDef spell) => Spell;

    private protected override string Parameters(string partition, SpellDef spell, string words)
    {
        var amount = ((EffectDef.DealDamage)spell.Effect).Amount;
        var number = amount is QuantityDef.Fixed fixedAmount
            ? DefinitionLiterals.Number(fixedAmount.Value) : FixedDamagePhrase.AnnouncedX;
        return $"{partition};{number};{RecipientOf(spell)!.Kind}";
    }

    private protected override string? Instruction(LineReading reading) =>
        IsLineFragment(reading.Self) && reading.Parameters.Split(';') is [Spell, var amount, var kind]
            && Recipients.FirstOrDefault(r => r.Kind == kind) is { } recipient
            ? FixedDamagePhrase.Print(reading.Self!, amount, recipient.Phrase)[..^1]
            : null;

    private protected override string? SelfIn(string words) => PartsOf(words)?.Source;

    // CR 201.5: the source is one of the face's own names. CR 601.2b: X is announced only for a cost that has it.
    private protected override bool Fits(string words, CardEntity face, PrintedLine printed) =>
        PartsOf(words) is var (source, amount, _) && source != OwnName && SelfReference.IsWholeReference(source, face)
        && (amount != FixedDamagePhrase.AnnouncedX || face.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true);

    protected override string SelfOf(CardEntity? card) => OwnName;

    // The citation's way back needs no words from the spell: what Accepts takes, the parameters say in full.
    private protected override bool Cites(SpellDef spell) => true;

    private protected override string? TargetSource(TargetSpec target, DefinitionSourceWriter writer) =>
        TargetSpecSource.TryWrite(target);

    private protected override IEnumerable<string> Imports(IReadOnlyList<string> targets) =>
        targets[0].StartsWith(nameof(TargetPhraseFamily), StringComparison.Ordinal)
            ? ["Majik.Core.Targeting", "Majik.Core.CardText.Families", "Majik.Core.Cards.Types",
                .. TargetSpecSource.NamespacesOf(targets[0])]
            : ["Majik.Core.Targeting"];
}
