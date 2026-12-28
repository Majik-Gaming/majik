using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Destroy all [group]." / "Exile all [group]." as one paragraph of an instant or a sorcery (#6518; CR 701.8, 701.13),
/// "each [group]" being the same set said in the singular. The group is fixed once, over every seat, as the spell resolves
/// (CR 608.2c, 608.2h), by current controller (CR 109.5), and leaves as one event (CR 603.10a). "They can't be regenerated."
/// is part of the line (CR 701.19c). A group is read by <see cref="AffectedGroupFamily.ReadSweepGroup"/>; a line with a
/// word it does not take ("except for", "of the chosen type", a target) is not read. A group of "mana value X or less" is
/// read only on a card whose cost has an X to announce (CR 107.3a).
/// <para>The citation is <c>family:group-removal(destroy;all creatures)</c>: the verb and the group's words, a list's commas
/// written "+".</para>
/// </summary>
public sealed class GroupRemovalFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "group-removal";

    private const string Destroy = "destroy";
    private const string NoRegeneration = "destroy-no-regeneration";
    private const string Exile = "exile";

    private static readonly Regex Line = new(
        @"^(?<verb>Destroy|Exile) (?<group>(?:all|each) [^.]+)\.(?<rider> (?:They|It) can't be regenerated\.)?$",
        RegexOptions.CultureInvariant);

    public GroupRemovalFamily() : base(FamilyName, "CR 608.2c", "CR 608.2h", "CR 603.10a", "CR 701.8", "CR 701.13",
        "CR 701.19c", "CR 702.12b", "CR 109.5", "CR 202.3") =>
        Info = Info with { Item = "Majik-Gaming/majik#6518", Partitions = [Destroy, NoRegeneration, Exile] };

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) => base.UnciteCore(citation.Replace('+', ','), card);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")))
            return null;
        var bare = LineText.Bare(text);
        if (ReadRemoval(bare) is not { } effect
            || effect.Removes?.ManaValue?.Value == QuantityDef.AnnouncedX
                && !(card.ManaCost ?? "").Contains("{X}", StringComparison.Ordinal)) return null;
        return new LineReading(FamilyName, $"{VerbOf(effect)};{AffectedGroupFamily.PrintSweepGroup(effect.Removes!)}");
    }

    // Both a spell paragraph and one trigger instruction use the same complete sentence and group grammar.
    internal static EffectDef? ReadRemoval(string text)
    {
        var match = Line.Match(text);
        if (!match.Success || AffectedGroupFamily.ReadSweepGroup(match.Groups["group"].Value) is not { } group)
            return null;
        var effect = Removal(match.Groups["verb"].Value == "Exile" ? Exile
            : match.Groups["rider"].Length > 0 ? NoRegeneration : Destroy, group);
        return PrintRemoval(effect) == text ? effect : null;
    }

    internal static string? PrintRemoval(EffectDef effect)
    {
        if (VerbOf(effect) is not { } verb || effect.Removes is not { } group
            || AffectedGroupFamily.PrintSweepGroup(group) is not { } printed) return null;
        var rider = verb != NoRegeneration ? "" : group.Distributive ? " It can't be regenerated." : " They can't be regenerated.";
        return $"{(verb == Exile ? "Exile" : "Destroy")} {printed}.{rider}";
    }

    private static string? VerbOf(EffectDef effect)
    {
        if (effect is EffectDef.Destroy destroy) return destroy.CantBeRegenerated ? NoRegeneration : Destroy;
        return effect is EffectDef.Exile { ForLinked: false, MayExileSecondInOwnMain: false, UntilSourceLeaves: null } ? Exile : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        EffectOf(reading) is { } effect ? PrintRemoval(effect) : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        EffectOf(reading) is { } effect ? new(Seq<TargetSpec>.Empty, effect) : null;

    private static EffectDef? EffectOf(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Self is not null || reading.Rest is not null
            || reading.Parameters.Split(';') is not [var verb, var words]
            || verb is not (Destroy or NoRegeneration or Exile)
            || AffectedGroupFamily.ReadSweepGroup(words) is not { } group)
            return null;
        return Removal(verb, group);
    }

    private static EffectDef Removal(string verb, Affected.Each group) => verb == Exile
        ? new EffectDef.Exile(group)
        : new EffectDef.Destroy(group) { CantBeRegenerated = verb == NoRegeneration };

    /// <summary>The spell of the card's one paragraph this family reads, for a spell built from the card's text; null when
    /// it reads none, or more than one.</summary>
    internal static SpellDef? SpellOf(CardEntity card)
    {
        var family = new GroupRemovalFamily();
        var read = PrintedLines.Of(card).Where(line => line.Number > 0)
            .Select(line => family.Read(card, line)).OfType<LineReading>().ToList();
        return read is [var reading] ? family.DefineSpell(reading) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        // The removal alone: a sequence with a removal among its steps is another family's.
        if (spell.Targets.Count != 0 || spell.Effect is not (EffectDef.Destroy or EffectDef.Exile)
            || spell.Effect is EffectDef.Exile { UntilSourceLeaves: not null }
            || spell.Effect.Removes is not { } group) return null;
        // Only a group this family reads.
        if (AffectedGroupFamily.PrintSweepGroup(group) is not { } words || AffectedGroupFamily.ReadSweepGroup(words) != group)
            return null;
        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }
}
