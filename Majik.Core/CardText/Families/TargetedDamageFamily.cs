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
public sealed class TargetedDamageFamily : WholeLineFamily, IAbilitySourceWriter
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

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains(" damage to ", StringComparison.Ordinal)) return null;
        var bare = LineText.Bare(text);
        var readings = PrintedLines.Of(card).Where(line => line.Number > 0 && line.RecordText == bare)
            .Select(line => ReadPrinted(line, card)).Distinct().ToArray();
        return readings is [var reading] ? reading : null;
    }

    private static LineReading? ReadPrinted(PrintedLine line, CardEntity card)
    {
        if (line.IsModal || line.Section.Kind != SectionKind.None) return null;
        Recipient? recipient = null;
        (string Source, string Amount) phrase = default;
        foreach (var candidate in Recipients)
        {
            if (FixedDamagePhrase.Read(line.Text, candidate.Phrase, announcedX: true) is not { } read) continue;
            (recipient, phrase) = (candidate, read);
            break;
        }
        if (recipient is null || phrase.Source == OwnName) return null;

        var face = card;
        if (line.Face is { } label)
        {
            if (card.Faces.Where(f => f.Name == label).Take(2).ToArray() is not [var printedFace]) return null;
            face = new CardEntity { Name = printedFace.Name, TypeLine = printedFace.TypeLine ?? "", ManaCost = printedFace.ManaCost };
        }
        else if (card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;

        if ((!LineText.IsA(face, "Instant") && !LineText.IsA(face, "Sorcery"))
            || !SelfReference.IsWholeReference(phrase.Source!, face)) return null;
        // CR 601.2b: X is announced only for a cost that has it.
        if (phrase.Amount == FixedDamagePhrase.AnnouncedX
            && face.ManaCost?.Contains("{X}", StringComparison.Ordinal) != true) return null;

        var reading = new LineReading(FamilyName, $"{Spell};{phrase.Amount};{recipient.Kind}", phrase.Source, line.Face);
        return FrameOf(reading) is null ? null : reading;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (PartsOf(reading) is not { } parts) return null;
        var text = FixedDamagePhrase.Print(reading.Self!, parts.Amount, parts.Recipient.Phrase);
        return reading.Rest is { } label ? $"{label}: {text}" : text;
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation);
        var readings = PrintedLines.Of(card).Where(line => line.Number > 0)
            .Select(line => ReadPrinted(line, card))
            .OfType<LineReading>().Where(reading => Cite(reading) == citation).Distinct().ToArray();
        return readings is [var reading] ? reading : null;
    }

    public override SpellDef? DefineSpell(LineReading reading) => FrameOf(reading);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Effect is not EffectDef.DealDamage damage || spell.Targets is not [var target]) return null;
        var recipient = Recipients.FirstOrDefault(r => r.Target == target);
        if (recipient is null) return null;
        // "any target" with a number is the any-target family's to write.
        var quantity = damage.Amount == QuantityDef.AnnouncedX ? "QuantityDef.AnnouncedX"
            : damage.Amount is QuantityDef.Fixed amount && recipient.Kind != AnyTargetKind
                ? $"new QuantityDef.Fixed({DefinitionLiterals.Number(amount.Value)})"
                : null;
        if (quantity is null || spell != SpellFor(damage.Amount, target) || TargetSpecSource.TryWrite(target) is not { } source)
            return null;

        var call = $"Spell(static targets => targets.Target({source}),\n"
            + $"            new EffectDef.DealDamage(new Affected.Target(0), {quantity}))";
        List<string> namespaces = ["Majik.Core.Targeting"];
        if (source.StartsWith(nameof(TargetPhraseFamily), StringComparison.Ordinal))
            namespaces.AddRange(["Majik.Core.CardText.Families", "Majik.Core.Cards.Types", .. TargetSpecSource.NamespacesOf(source)]);
        return AbilitySourceCall.Needing(call, [.. namespaces]);
    }

    private static (string Amount, Recipient Recipient)? PartsOf(LineReading reading)
    {
        if (reading.Family != FamilyName || !IsLineFragment(reading.Self)
            || (reading.Rest is not null && !IsLineFragment(reading.Rest))
            || reading.Parameters.Split(';') is not [Spell, var amount, var kind]
            || Recipients.FirstOrDefault(r => r.Kind == kind) is not { } recipient) return null;
        var isX = amount == FixedDamagePhrase.AnnouncedX;
        if (!isX && (!int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number <= 0 || amount != DefinitionLiterals.Number(number) || kind == AnyTargetKind)) return null;
        return (amount, recipient);
    }

    private static SpellDef? FrameOf(LineReading reading) => PartsOf(reading) is not { } parts ? null
        : SpellFor(parts.Amount == FixedDamagePhrase.AnnouncedX
            ? QuantityDef.AnnouncedX
            : new QuantityDef.Fixed(int.Parse(parts.Amount, NumberStyles.None, CultureInfo.InvariantCulture)), parts.Recipient.Target);

    private static bool IsLineFragment(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text == text.Trim() && !text.Any(char.IsControl);

    private static SpellDef? SpellFor(QuantityDef amount, TargetSpec target) => amount is QuantityDef.Fixed { Value: <= 0 }
        ? null
        : new(Seq.Of(target), new EffectDef.DealDamage(new Affected.Target(0), amount));
}
