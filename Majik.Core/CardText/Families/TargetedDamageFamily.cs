using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>One paragraph of an instant or sorcery dealing fixed damage to one creature, optionally restricted to
/// attacking or blocking (CR 506.4, 508.1k, 509.1g). Its controller
/// chooses the creature while casting (CR 115.1a, 601.2c). If the target is still legal (CR 608.2b), the spell deals the
/// damage through the shared replacement and prevention path (CR 120.2, 120.4b). The other paragraphs and faces each
/// need their own proof. The generator refuses layouts and spell instructions it cannot compose.</summary>
/// <remarks>
/// The caster may choose a creature of any controller. A paragraph beside another instruction, or on a card of several faces,
/// is read too; every other line still needs its own proof (#6121).
/// </remarks>
public sealed class TargetedDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "targeted-damage";
    private const string Spell = SpellFrame;
    private const string Creature = "creature";
    private const string CreaturePhrase = "target creature";
    private const string CombatCreaturePhrase = "target attacking or blocking creature";
    internal const string CombatCreature = "attacking-or-blocking-creature";
    internal static readonly TargetSpec AttackingOrBlockingCreature = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents((ObjectFilter.Attacking | new ObjectFilter.Blocking()) & ObjectFilter.Is(CardType.Creature)),
        1, 1, new TargetRules()));

    /// <summary>The unrestricted creature spell partition.</summary>
    public const string SpellFrame = "spell";
    /// <summary>The spell partition for a creature in combat (#6487).</summary>
    public const string CombatSpellPartition = "combat-creature-spell";

    public TargetedDamageFamily() : base(FamilyName, "CR 115.1a", "CR 120.2", "CR 120.3e", "CR 120.4b", "CR 601.2c", "CR 608.2b",
        "CR 707.10") =>
        Info = Info with { Item = "Majik-Gaming/majik#6121", Form = ProofForm.Scenarios, Partitions = [SpellFrame, CombatSpellPartition] };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !(text.Contains(" damage to " + CreaturePhrase + ".", StringComparison.Ordinal)
            || text.Contains(" damage to " + CombatCreaturePhrase + ".", StringComparison.Ordinal))) return null;
        var bare = LineText.Bare(text);
        var readings = PrintedLines.Of(card).Where(line => line.Number > 0 && line.RecordText == bare)
            .Select(line => ReadPrinted(line, card)).Distinct().ToArray();
        return readings is [var reading] ? reading : null;
    }

    private static LineReading? ReadPrinted(PrintedLine line, CardEntity card)
    {
        if (line.IsModal || line.Section.Kind != SectionKind.None) return null;
        var combat = line.Text.EndsWith(" damage to " + CombatCreaturePhrase + ".", StringComparison.Ordinal);
        var target = combat ? CombatCreaturePhrase : CreaturePhrase;
        if (FixedDamagePhrase.Read(line.Text, target) is not { } phrase || phrase.Source == OwnName) return null;

        var face = card;
        if (line.Face is { } label)
        {
            if (card.Faces.Where(f => f.Name == label).Take(2).ToArray() is not [var printedFace]) return null;
            face = new CardEntity { Name = printedFace.Name, TypeLine = printedFace.TypeLine ?? "" };
        }
        else if (card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;

        if ((!LineText.IsA(face, "Instant") && !LineText.IsA(face, "Sorcery"))
            || !SelfReference.IsWholeReference(phrase.Source, face)) return null;

        var reading = new LineReading(FamilyName, $"{Spell};{phrase.Amount};{(combat ? CombatCreature : Creature)}", phrase.Source, line.Face);
        if (FrameOf(reading) is not { } frame) return null;
        var grammar = Grammar.Engine.Start();
        return grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(target)) == frame.Targets[0] ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (FrameOf(reading) is not { Effect: EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } } frame) return null;
        var text = FixedDamagePhrase.Print(reading.Self!, DefinitionLiterals.Number(amount.Value), frame.Targets[0].Description);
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
        if (spell.Effect is not EffectDef.DealDamage { Amount: QuantityDef.Fixed amount }
            || spell.Targets is not [var target]
            || (target != TargetSpec.CreaturePermanent && target != AttackingOrBlockingCreature)
            || spell != SpellFor(amount.Value, target)
            || TargetSpecSource.TryWrite(target) is not { } source) return null;

        var call = $"Spell(static targets => targets.Target({source}),\n"
            + $"            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(amount.Value)})))";
        return target == TargetSpec.CreaturePermanent
            ? AbilitySourceCall.Needing(call, "Majik.Core.Targeting")
            : AbilitySourceCall.Needing(call, "Majik.Core.Targeting", "Majik.Core.CardText.Families", "Majik.Core.Cards.Types");
    }

    private static SpellDef? FrameOf(LineReading reading) =>
        reading.Family == FamilyName && IsLineFragment(reading.Self) && (reading.Rest is null || IsLineFragment(reading.Rest))
        && reading.Parameters.Split(';') is [Spell, var digits, var kind]
        && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && digits == DefinitionLiterals.Number(amount)
            ? kind switch
            {
                Creature => SpellFor(amount, TargetSpec.CreaturePermanent),
                CombatCreature => SpellFor(amount, AttackingOrBlockingCreature),
                _ => null,
            }
            : null;

    private static bool IsLineFragment(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text == text.Trim() && !text.Any(char.IsControl);

    private static SpellDef? SpellFor(int amount, TargetSpec target) => amount > 0
        ? new(Seq.Of(target), new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))
        : null;
}
