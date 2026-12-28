using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A first-main-phase trigger exiles a target from any graveyard; the land branch adds mana as
/// part of resolving the targeted ability (CR 505.1a, 605.1b, 608.2h).</summary>
internal sealed class ExileGraveyardCardBranchRow : TriggerInstructionRow
{
    private const string Start = "exile " + GraveyardTargetPhrase.AnyGraveyardWords + ". If it was a land card, add ";
    private const string Otherwise = ". Otherwise, ";
    private const string And = " and ";
    private const string Symbols = "WUBRG";

    internal override string Id => "exile-graveyard-card-branch";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileTargetThenByType;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ExileTargetThenByType
    {
        Slot: 0, Type: CardType.Land, IfType: EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Step, Colors: [var a, var b] },
        Otherwise: EffectDef.Sequence { Steps: [EffectDef.GainLife { Amount: QuantityDef.Fixed }, var damage] },
    } && a < ManaColor.Colorless && b < ManaColor.Colorless && FixedOpponentDamage.HasShape(damage);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == GraveyardTargetPhrase.AnyGraveyardCard;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.YourStep { Step: StepStateType.PreCombatMain } && condition is null;
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Start, StringComparison.Ordinal)
            || phrase.Text[Start.Length..].Split(Otherwise, 2) is not [var mana, var rest]
            || mana.Split(" or ", 2) is not [var first, var second]
            || Color(first) is not { } a || Color(second) is not { } b || a == b
            || rest.Split(And, 2) is not [var gainWords, var damageWords]
            || session.Read<EffectDef.GainLife>(NodeKind.Effect, phrase with { Text = gainWords }) is not { Amount: QuantityDef.Fixed } gain
            || FixedOpponentDamage.Read(phrase with { Text = damageWords }) is not { } damage) return null;

        return new EffectDef.ExileTargetThenByType(session.DeclareTarget(GraveyardTargetPhrase.AnyGraveyardCard), CardType.Land,
            new EffectDef.AddManaOfChosenColor(Seq.Of(a, b)), new EffectDef.Sequence(Seq.Of<EffectDef>(gain, damage)));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileTargetThenByType
        {
            Slot: 0, Type: CardType.Land, IfType: EffectDef.AddManaOfChosenColor { Colors: [var a, var b] },
            Otherwise: EffectDef.Sequence { Steps: [EffectDef.GainLife gain, var damage] },
        } && Matches(effect) && FixedOpponentDamage.Render(damage) is { } printed
            ? Start + $"{{{Symbols[(int)a]}}} or {{{Symbols[(int)b]}}}" + Otherwise
                + renderer.Render(NodeKind.Effect, gain) + And + printed
            : null;

    private static ManaColor? Color(string word) =>
        word is ['{', var symbol, '}'] && Symbols.IndexOf(symbol) is var index and >= 0 ? (ManaColor)index : null;
}
