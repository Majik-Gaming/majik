using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A revealed top card, an optional resolving cast, and the printed alternative (CR 608.2c, 608.2g, 701.20).</summary>
internal sealed class RevealTopCastRow : TriggerInstructionRow
{
    internal const string Name = "reveal-top-cast";
    private const string Reveal = "reveal the top card of your library. ";
    private const string CountedCast = Reveal + "You may cast that card without paying its mana cost "
        + "if that spell's mana value is equal to or less than ";
    private const string Count = "the number of differently named lands you control";
    private const string LandThenDraw = ". If it's a land card, you may put it onto the battlefield tapped. "
        + "If that card is still on top of your library, draw a card";
    private const string LesserThenHand = Reveal + "You may cast it without paying its mana cost if it's a spell with "
        + "lesser mana value. If you don't cast it, put it into your hand";
    private const string OddThenDraw = Reveal + "You may cast it without paying its mana cost if its mana value is odd. "
        + "If you don't cast it, draw a card";

    internal override string Id => Name;
    internal override bool Records(EffectDef effect) => effect is EffectDef.RevealTopCast;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.RevealTopCast reveal && Words(reveal) is not null;
    internal override bool Joins(EffectDef effect) => false;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is null && effect is EffectDef.RevealTopCast reveal && (reveal.Limit switch
        {
            RevealTopCastLimit.CountedMaximum => trigger is TriggerDef.EntersOrAttacksSelf,
            RevealTopCastLimit.BelowTriggeringSpell => trigger is TriggerDef.SpellCast { Nth: not null },
            RevealTopCastLimit.OddCard => trigger is TriggerDef.AttacksSelf { While: null },
            _ => false,
        });

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (phrase.AsStep || !phrase.Text.StartsWith(Reveal, StringComparison.Ordinal)) return null;
        return phrase.Text switch
        {
            CountedCast + Count + LandThenDraw when session.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = Count }) is { } count =>
                new EffectDef.RevealTopCast(RevealTopCastLimit.CountedMaximum, RevealTopCastFallback.DrawIfStillOnTop,
                    count, MayPutLandTapped: true),
            LesserThenHand when phrase.HasAnnouncedCastCharacteristics =>
                new EffectDef.RevealTopCast(RevealTopCastLimit.BelowTriggeringSpell, RevealTopCastFallback.PutIntoHandIfNotCast),
            OddThenDraw => new EffectDef.RevealTopCast(RevealTopCastLimit.OddCard, RevealTopCastFallback.DrawIfNotCast),
            _ => null,
        };
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.RevealTopCast reveal ? Words(reveal) : null;

    private static string? Words(EffectDef.RevealTopCast reveal) => reveal.Limit switch
    {
        RevealTopCastLimit.CountedMaximum when reveal is
            { Fallback: RevealTopCastFallback.DrawIfStillOnTop, MayPutLandTapped: true, Maximum: { } count }
            && CountQuantityFamily.CountedWords(count) == Count => CountedCast + Count + LandThenDraw,
        RevealTopCastLimit.BelowTriggeringSpell when reveal is
            { Fallback: RevealTopCastFallback.PutIntoHandIfNotCast, Maximum: null, MayPutLandTapped: false } => LesserThenHand,
        RevealTopCastLimit.OddCard when reveal is
            { Fallback: RevealTopCastFallback.DrawIfNotCast, Maximum: null, MayPutLandTapped: false } => OddThenDraw,
        _ => null,
    };
}
