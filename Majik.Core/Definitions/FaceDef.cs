using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>
/// One face of a card: its printed line 0, its abilities in printed order (one for each
/// printed ability) and, for an instant or a sorcery, its spell ability (CR 113.3a). A
/// link between abilities of the face is checked here: a reader (<see cref="LinkDef"/>) has
/// exactly one setter of its slot on the same face (CR 607.1, 607.2d, 614.12).
/// </summary>
public sealed record FaceDef : IDefinitionData
{
    public FaceDef(PrintedFace printed, Seq<Layers.AbilityDef> abilities = default, SpellDef? spell = null)
    {
        ArgumentNullException.ThrowIfNull(printed);
        Printed = printed;
        Abilities = abilities;
        Spell = spell;
        EntryStatics = EntryStaticAbilities.Of(abilities);

        var setters = abilities.OfType<FrameDef>().Select(frame => frame.Sets).OfType<ChoiceSlot>().ToList();
        var readers = abilities.OfType<FrameDef>().SelectMany(frame => frame.Reads)
            .Concat(spell?.Effect.Links ?? []);
        foreach (var reader in readers)
        {
            var found = setters.Count(slot => slot == reader.ReadsSlot);
            if (found != 1)
                throw new ArgumentException(
                    $"{printed.Name}: a link reads the {reader.ReadsSlot} choice, which {found} abilities of the face set (CR 607.2d needs one).",
                    nameof(abilities));
        }
    }

    public PrintedFace Printed { get; }

    public Seq<Layers.AbilityDef> Abilities { get; }

    public SpellDef? Spell { get; }

    [DefinitionDerived("The constructor compiles the battlefield statics from Abilities.")]
    internal EntryStaticAbilities EntryStatics { get; }

    // The derived layer data is cached on the face and adds nothing to its identity.
    public bool Equals(FaceDef? other) =>
        other is not null && Printed == other.Printed && Abilities.Equals(other.Abilities) && Spell == other.Spell;

    public override int GetHashCode() => HashCode.Combine(Printed, Abilities, Spell);

    /// <summary>The spell of an inset face with no card at hand (<see cref="CardData.Adventures.AdventureSpec.Of"/>):
    /// a cast binds it to its card instead.
    /// Every delegate read from one face is equal to the next, so the specs of one face are too.</summary>
    internal Func<Players.Player, Func<object, object>, Game.SpellDefinition> InsetSpell => BindInsetSpell;

    private Game.SpellDefinition BindInsetSpell(Players.Player caster, Func<object, object> resolve) =>
        Spell!.ToSpellDefinition(null, Printed.Name, Printed.ManaCost);

    /// <summary>CR 702.8a. The face has flash among its own abilities.</summary>
    internal bool HasFlash => Abilities.OfType<Layers.AbilityDef.Keyword>()
        .Any(keyword => string.Equals(keyword.Name, "Flash", StringComparison.OrdinalIgnoreCase));

    /// <summary>CR 715.2d. The greatest chapter number of the face's chapter lines; 0 with none.</summary>
    public int FinalChapter => Abilities.OfType<ChapterDef>().SelectMany(line => line.Chapters).DefaultIfEmpty().Max();
}
