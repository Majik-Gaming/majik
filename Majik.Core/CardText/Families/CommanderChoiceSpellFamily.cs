using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Choose one. If you control a commander as you cast this spell, you may choose both instead." with its modes, the one
/// spell ability of a one-face instant or sorcery (CR 113.3a, 601.2b, 700.2, 903.3). The line is read only when the header
/// and every mode are read, so a card with another mode stays refused until that mode has a reader and games. The modes
/// read: "Create a token that's a copy of target permanent, except it's ..." with the exceptions of
/// <see cref="CopyExceptionPhrase"/> (CR 707.9), but not a name; and "Target player draws cards equal to the greatest mana
/// value among permanents you control.", counted for the caster as the mode is carried out (CR 109.5, 202.3, 608.2c). The
/// parameters are the modes in printed order. The definition is a targetless <see cref="SpellDef"/> of a
/// <see cref="EffectDef.Modal"/> with a <see cref="ModeLimit"/>, which the family writes itself.
/// </summary>
public sealed class CommanderChoiceSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "commander-choice-spell";

    private const string Header = "Choose one. If you control a commander as you cast this spell, you may choose both instead.";
    private const string Bullet = "• ";
    private const string CopyWords = "Create a token that's a copy of target permanent, except ";
    private const string CopyMode = "copy:";
    private const string DrawWords =
        "Target player draws cards equal to the greatest mana value among permanents you control.";
    private const string DrawMode = "draw:greatest-mana-value";

    private static readonly ModeLimit Limit = new(new ConditionDef.YouControl(new ObjectFilter.IsCommander()), 1);

    private static readonly EffectDef.PlayersDraw Draw = new(new Drawers.Target(0),
        new QuantityDef.InView(Quantity.GreatestManaValue(Selector.Permanents(ObjectFilter.YouControl))));

    private static TargetSpec AnyPermanent =>
        TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(ObjectFilter.Any), 1, 1, new TargetRules()));

    /// <summary>The printed words of a mode this family reads, from its typed targets and effect, or null. A modal's prompt
    /// is derived from them, so a generated definition holds no rules text.</summary>
    internal static string? PrintMode(Seq<TargetSpec> targets, EffectDef effect)
    {
        if (targets is not [var target]) return null;
        if (effect is EffectDef.PlayersDraw draw)
            return draw == Draw && target == TargetSpec.Player() ? DrawWords : null;
        return effect is EffectDef.CreateTokenCopies
            {
                Of: CopiedObject.Target { Slot: 0 }, Count: QuantityDef.Fixed { Value: 1 }, Except: { Name: null } except,
            }
            && target == AnyPermanent && CopyExceptionPhrase.Write(except, OwnName) is { } words
            ? $"{CopyWords}{words}." : null;
    }

    public CommanderChoiceSpellFamily() : base(FamilyName, "CR 113.3a", "CR 601.2b", "CR 700.2", "CR 903.3", "CR 608.2b",
        "CR 608.2c", "CR 608.2h", "CR 707.9b", "CR 111.2", "CR 109.5", "CR 202.3", "CR 121.2")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350731739" };
    }

    protected override bool ReadsModalParagraphs => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed is not { Face: null, IsModal: true, Parts: [var header, var first, var second] }
            || header.Text != Header || card.Layout is not (null or "normal") || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            || ParameterOf(first) is not { } one || ParameterOf(second) is not { } two) return null;
        var reading = new LineReading(Name, $"{one};{two}");
        return PrintLine(reading) == text ? reading : null;
    }

    private static string? ParameterOf(LinePart mode)
    {
        if (mode.Section.Kind != SectionKind.Mode || !mode.Text.StartsWith(Bullet, StringComparison.Ordinal)) return null;
        var words = mode.Text[Bullet.Length..];
        if (words == DrawWords) return DrawMode;
        if (words.StartsWith(CopyWords, StringComparison.Ordinal) && words.EndsWith('.'))
        {
            var exceptions = words[CopyWords.Length..^1];
            return Exceptions(exceptions) is null ? null : CopyMode + exceptions;
        }

        return null;
    }

    // A spell's copy has no name of its own to keep: "its name is" is refused.
    private static CopyExceptionsDef? Exceptions(string words) =>
        CopyExceptionPhrase.Read(words, OwnName) is { Name: null } read ? read : null;

    private static ModeDef? ModeOf(string parameter)
    {
        if (parameter == DrawMode) return EffectDef.Modal.CreateMode(Seq.Of(TargetSpec.Player()), Draw);
        if (!parameter.StartsWith(CopyMode, StringComparison.Ordinal)
            || Exceptions(parameter[CopyMode.Length..]) is not { } except) return null;
        return EffectDef.Modal.CreateMode(Seq.Of(AnyPermanent),
            new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1), except));
    }

    private static EffectDef.Modal? Frame(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Self is not null || reading.Rest is not null
            || reading.Parameters.Split(';') is not [var first, var second] || first == second
            || ModeOf(first) is not { } one || ModeOf(second) is not { } two) return null;
        return new EffectDef.Modal(1, 2, Seq.Of(one, two), Limit);
    }

    protected override string? PrintLine(LineReading reading) => Frame(reading) is { } modal
        ? Header + string.Concat(modal.Modes.Select(mode => $" {Bullet}{mode.Text}"))
        : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        Frame(reading) is { } modal ? new SpellDef(Seq<TargetSpec>.Empty, modal) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.Modal { Limit: not null } modal }
            || !modal.Modes.All(mode => PrintMode(mode.Targets, mode.Effect) is not null)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return modal.TargetedSourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {source})", [.. writer.Namespaces])
            : null;
    }
}
