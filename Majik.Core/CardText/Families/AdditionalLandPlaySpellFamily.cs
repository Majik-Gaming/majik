using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "You may play an additional land this turn." as one whole spell paragraph (CR 305.2, 305.3).
/// Resolving it raises the controller's allowance for this turn. The choice is whether to play a land later.
/// A single trailing "Draw a card." composes with the permission in printed order (CR 608.2c).
/// </summary>
public sealed class AdditionalLandPlaySpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "additional-land-play-this-turn";

    private const string Permission = "You may play an additional land this turn.";
    private const string OneLand = "1";

    public AdditionalLandPlaySpellFamily() : base(FamilyName, "CR 113.3a", "CR 305.1", "CR 305.2", "CR 305.3", "CR 608.2c") =>
        Info = Info with { Item = "Majik-Gaming/majik#4237" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Permission && card is not null && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
        && LineText.HasOneFace(card) && LineText.UnconditionalParagraph(card, text) is { Face: null }
            ? new LineReading(Name, OneLand)
            : null;

    protected override string? PrintLine(LineReading reading) => IsPermission(reading) ? Permission : null;

    public override SpellDef? DefineSpell(LineReading reading) => IsPermission(reading)
        ? new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.AdditionalLandPlayThisTurn())
        : null;

    private bool IsPermission(LineReading reading) =>
        reading.Family == Name && reading is { Parameters: OneLand, Self: null, Rest: null };

    internal static bool CanPrecedeTrailingDraw(EffectDef first, EffectDef second) =>
        first is EffectDef.AdditionalLandPlayThisTurn
        && second is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets.Count != 0 || (spell.Effect is not EffectDef.AdditionalLandPlayThisTurn
            && (spell.Effect is not EffectDef.Sequence { Steps: [var first, var second] }
                || !CanPrecedeTrailingDraw(first, second))))
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } body
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {body})", [.. writer.Namespaces])
            : null;
    }
}
