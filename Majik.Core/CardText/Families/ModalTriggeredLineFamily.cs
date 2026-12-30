using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Mandatory self-death and attack-or-block triggers with one choice among targetless modes, and attack triggers
/// with one choice between two proved modes, a mode naming its own target (CR 601.2c, 603.3c, 603.3d, 700.2).</summary>
public sealed class ModalTriggeredLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string ChooseOne = ", choose one —";
    private const string Bullet = "• ";
    private const string DeathChoice = "dies;exile-two-through-next-turn;three-treasures";
    private const string CombatChoice = "attacks-or-blocks;beast;life;draw";
    private const string AttackChoice = "attacks;";

    // A mode of an attack trigger is one of these: its words, and the effect and targets they are.
    private static readonly AttackMode[] AttackModes =
    [
        new("rummage", "Discard a card. If you do, draw a card.", [], new EffectDef.DiscardThenDraw(new EffectDef.Draw(QuantityDef.Of(1)))),
        new("exile-card", "Exile target card from a graveyard.", [GraveyardTargetPhrase.AnyGraveyardCard],
            new EffectDef.ExileFromGraveyards(new GraveyardCards.Target(0))),
        new("exile-up-to-one-card", "Exile up to one target card from a graveyard.", [GraveyardTargetPhrase.UpToOneGraveyardCard],
            new EffectDef.ExileFromGraveyards(new GraveyardCards.Target(0))),
    ];

    private sealed record AttackMode(string Id, string Words, TargetSpec[] Targets, EffectDef Effect)
    {
        internal ModeDef Mode => new(Words, Seq.Of(Targets), Effect);
    }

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
            TriggerDef.AttacksSelf { PrintedReference: { } self } when printed.Parts is [_, _, _]
                && ModeOf(first) is { } one && ModeOf(second) is { } other && one != other
                => new LineReading(Name, $"{AttackChoice}{one.Id};{other.Id}", self),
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

    private static AttackMode? ModeOf(LinePart mode)
    {
        foreach (var known in AttackModes)
            if (mode.Text.Length == Bullet.Length + known.Words.Length && mode.Text.StartsWith(Bullet, StringComparison.Ordinal)
                && mode.Text.EndsWith(known.Words, StringComparison.Ordinal)) return known;
        return null;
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
            _ => AttackFrame(reading.Parameters, reading.Self),
        };
    }

    private static TriggeredAbilityDef? AttackFrame(string parameters, string self)
    {
        if (!parameters.StartsWith(AttackChoice, StringComparison.Ordinal)) return null;
        var ids = parameters[AttackChoice.Length..].Split(';');
        if (ids.Length != 2 || ids[0] == ids[1]) return null;
        var first = Array.Find(AttackModes, mode => mode.Id == ids[0]);
        var second = Array.Find(AttackModes, mode => mode.Id == ids[1]);
        return first is null || second is null ? null
            : new(new TriggerDef.AttacksSelf(self), new EffectDef.Modal(1, 1, Seq.Of(first.Mode, second.Mode)));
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

        // An attack trigger's modes are a fixed table: the call that builds the frame from their names writes it.
        if (frame.When is TriggerDef.AttacksSelf { PrintedReference: { } self })
            return AbilitySourceCall.Needing($"WithAbility(ModalTriggeredLineFamily.AttackChoiceOf("
                + $"{DefinitionLiterals.Literal(IdOf(modal.Modes[0]))}, {DefinitionLiterals.Literal(IdOf(modal.Modes[1]))}, "
                + $"{DefinitionLiterals.Literal(self)}))", "Majik.Core.CardText.Families");

        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    private static string IdOf(ModeDef mode) => Array.Find(AttackModes, known => known.Mode == mode)!.Id;

    /// <summary>The attack trigger whose controller chooses one of the two named modes, as written into source.</summary>
    public static TriggeredAbilityDef AttackChoiceOf(string first, string second, string self) =>
        AttackFrame($"{AttackChoice}{first};{second}", self)
        ?? throw new ArgumentException($"No attack choice of '{first}' and '{second}'.", nameof(first));

    private static bool HasSupportedModes(TriggerDef trigger, EffectDef.Modal modal) => trigger switch
    {
        TriggerDef.DiesSelf { PrintedReference: not null } => modal.Modes is [var first, var second]
            && first.Effect == Exile && second.Effect == Treasure,
        TriggerDef.AttacksOrBlocksSelf { PrintedReference: not null } => modal.Modes is [var first, var second, var third]
            && first.Effect == Beast && second.Effect == Life && third.Effect == Draw,
        TriggerDef.AttacksSelf { PrintedReference: not null } => modal.Modes is [var first, var second]
            && first != second && Array.Exists(AttackModes, mode => mode.Mode == first)
            && Array.Exists(AttackModes, mode => mode.Mode == second),
        _ => false,
    };
}
