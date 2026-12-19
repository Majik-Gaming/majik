using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>A spell makes the target permanent's owner shuffle it into their library, publicly reveal
/// the top card and put it onto the battlefield if it is a permanent card.</summary>
public sealed class ShufflePermanentAndRevealFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "shuffle-permanent-and-reveal";
    private const string Parameters = "permanent";
    private const string Wording = "The owner of target permanent shuffles it into their library, then reveals the top card of their library. "
        + "If it's a permanent card, they put it onto the battlefield.";
    private static readonly SpellDef Frame = new(Seq.Of(TargetSpec.Permanent()),
        new EffectDef.ShufflePermanentAndReveal(new Affected.Target(0)));

    public ShufflePermanentAndRevealFamily() : base(FamilyName, "CR 110.4a", "CR 608.2b", "CR 701.20a", "CR 701.24c") =>
        Info = Info with { Item = "Majik-Gaming/majik#6617" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Wording && card is not null && LineText.IsInstantOrSorcery(card)
        && LineText.UnconditionalParagraph(card, text) is { Face: null }
            ? new(Name, Parameters)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameters, Self: null, Rest: null } ? Wording : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null ? Frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) => spell == Frame
        ? AbilitySourceCall.Needing("Spell(static targets => targets.Target(TargetSpec.Permanent()),\n"
            + "            new EffectDef.ShufflePermanentAndReveal(new Affected.Target(0)))", "Majik.Core.Targeting")
        : null;
}
