using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Mandatory self-death and attack-or-block triggers with one choice among targetless modes (CR 603.3c, 700.2).</summary>
public sealed class ModalTriggeredLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string ChooseOne = ", choose one —";
    private const string Bullet = "• ";
    private const string DeathChoice = "dies;exile-two-through-next-turn;three-treasures";
    private const string CombatChoice = "attacks-or-blocks;beast;life;draw";

    private static readonly EffectDef.ExileTopForPlay Exile = new(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn };
    private static readonly EffectDef.CreatePredefinedTokens Treasure = new(QuantityDef.Of(3), PredefinedToken.Treasure);
    private static readonly EffectDef.CreateCreatureTokens Beast = new(QuantityDef.Of(1), 3, 3, ManaColor.Green,
        Seq.Of(CardSubtype.Beast), default);
    private static readonly EffectDef.GainLife Life = new(QuantityDef.Of(3));
    private static readonly EffectDef.Draw Draw = new(QuantityDef.Of(1));

    public ModalTriggeredLineFamily() : base("modal-triggered", "CR 603.3c", "CR 603.6c", "CR 700.2", "CR 508.3a", "CR 509.3a",
        "CR 111.10a", "CR 406", "CR 611.2a")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348754113" };
    }

    protected override bool ReadsModalParagraphs => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed is not { Face: null, IsModal: true } || card.Layout is not (null or "normal") || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || printed.Parts is not [var header, var first, var second, ..]
            || !header.Text.EndsWith(ChooseOne, StringComparison.Ordinal)
            || first.Section is not { Kind: SectionKind.Mode, Label: "1" }
            || second.Section is not { Kind: SectionKind.Mode, Label: "2" }) return null;

        var grammar = Grammar.Engine.Start(card);
        var trigger = grammar.Read<TriggerDef>(NodeKind.Trigger, new Phrase(header.Text[..^ChooseOne.Length]));
        var reading = trigger switch
        {
            TriggerDef.DiesSelf { PrintedReference: { } self } when printed.Parts is [_, _, _]
                && ReadMode<EffectDef.ExileTopForPlay>(first, grammar) == Exile
                && ReadMode<EffectDef.CreatePredefinedTokens>(second, grammar) == Treasure
                => new LineReading(Name, DeathChoice, self),
            TriggerDef.AttacksOrBlocksSelf { PrintedReference: { } self } when printed.Parts is [_, _, _, var third]
                && third.Section is { Kind: SectionKind.Mode, Label: "3" }
                && ReadMode<EffectDef.CreateCreatureTokens>(first, grammar) == Beast
                && ReadMode<EffectDef.GainLife>(second, grammar) == Life
                && ReadMode<EffectDef.Draw>(third, grammar) == Draw
                => new LineReading(Name, CombatChoice, self),
            _ => null,
        };
        return reading is not null && grammar.Targets.Count == 0 && PrintLine(reading) == text ? reading : null;
    }

    private static TEffect? ReadMode<TEffect>(LinePart mode, Grammar.Session grammar)
        where TEffect : EffectDef, IEquatable<TEffect>
    {
        var text = mode.Text;
        if (text.Length <= Bullet.Length + 1 || !text.StartsWith(Bullet, StringComparison.Ordinal)
            || !text.EndsWith('.')) return null;
        return grammar.Read<TEffect>(NodeKind.Effect, new Phrase(SliceInfo.Lower(text[Bullet.Length..^1])));
    }

    protected override string? PrintLine(LineReading reading) => Frame(reading) is { Effect: EffectDef.Modal modal } frame
        ? Grammar.Engine.Start().Render(NodeKind.Trigger, frame.When) + ChooseOne
            + string.Concat(modal.Modes.Select(mode => $" {Bullet}{mode.Text}"))
        : null;

    private TriggeredAbilityDef? Frame(LineReading reading)
    {
        if (reading.Family != Name || reading.Rest is not null || string.IsNullOrWhiteSpace(reading.Self)) return null;
        return reading.Parameters switch
        {
            DeathChoice => new(new TriggerDef.DiesSelf(reading.Self), EffectDef.Modal.ChooseOne(Exile, Treasure)),
            CombatChoice => new(new TriggerDef.AttacksOrBlocksSelf(reading.Self), EffectDef.Modal.ChooseOne(Beast, Life, Draw)),
            _ => null,
        };
    }

    internal static TriggeredAbilityDef? FrameOf(CardEntity card, PrintedLine line)
    {
        var family = new ModalTriggeredLineFamily();
        return family.Read(card, line) is { } reading ? family.Frame(reading) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef
            {
                If: null, Optional: false,
                Word: null, Targets.Count: 0, Effect: EffectDef.Modal { Min: 1, Max: 1 } modal,
            } frame || !HasSupportedModes(frame.When, modal))
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    private static bool HasSupportedModes(TriggerDef trigger, EffectDef.Modal modal) => trigger switch
    {
        TriggerDef.DiesSelf { PrintedReference: not null } => modal.Modes is [var first, var second]
            && first.Effect == Exile && second.Effect == Treasure,
        TriggerDef.AttacksOrBlocksSelf { PrintedReference: not null } => modal.Modes is [var first, var second, var third]
            && first.Effect == Beast && second.Effect == Life && third.Effect == Draw,
        _ => false,
    };
}
