using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent's activated line that looks at the top cards of its controller's library, takes a revealed card
/// of a kind to hand and bottoms the rest (CR 401.4, 602.2b, 608.2c, 701.20). The costs are mana without X, {T} and
/// sacrificing the source, read by the activated frame; the effect is <see cref="LookAndTakePhrase"/>. The parameters are
/// <c>mana;flags;count;kind</c>: the mana as printed (empty for none), "T" for {T} and "S" for the sacrifice, the number
/// looked at and the kind's words.</summary>
public sealed class LookAndTakeActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "look-take-activation";

    public LookAndTakeActivationFamily() : base(FamilyName, "CR 401.4", "CR 602.2b", "CR 608.2c", "CR 701.20") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350782473" };

    /// <summary>The ability the printed <paramref name="line"/> of <paramref name="card"/> is, or null when the line is not
    /// this family's. The text binder of a card built from its words asks this of each printed activation.</summary>
    internal static ActivatedAbilityDef? Frame(CardEntity card, string line) =>
        IsPermanentCard(card) ? Read(line, card) : null;

    protected override IReadOnlyList<string> RequiredWords { get; } = [": Look at the top "];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && IsPermanentCard(card) && Read(text, card) is { } frame ? new(Name, Parameters(frame)) : null;

    protected override string? PrintLine(LineReading reading) =>
        FrameOf(reading) is { } frame ? Print(frame) : null;

    public override Seq<Layers.AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<Layers.AbilityDef>(frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(Layers.AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Supports(frame) ? Print(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(Layers.AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || !Supports(frame)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (frame.Effect.SourceIn(writer) is not { } effect) return null;
        var costs = string.Join(", ", frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, writer.Namespaces)));
        return AbilitySourceCall.Needing($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({costs}), [],\n            {effect}, TimingDef.AnyTime))",
            [.. writer.Namespaces]);
    }

    private static bool IsPermanentCard(CardEntity card) =>
        card is { Faces.Count: 0, Layout: null or "normal" }
        && (LineText.IsA(card, "Artifact") || LineText.IsA(card, "Creature") || LineText.IsA(card, "Land")
            || LineText.IsA(card, "Enchantment"));

    private static ActivatedAbilityDef? Read(string text, CardEntity card) =>
        ActivatedFrameFamily.Read(new Phrase(text, card), Grammar.Engine.Start(), static (effect, _) =>
            LookAndTakeRow.Read(effect.Text) is { Count: > 1, OnMiss: null } look ? look : null) is { } frame && Supports(frame) && Print(frame) == text ? frame : null;

    // Written from the frame alone; a frame whose costs are in another order than mana, {T}, sacrifice reads back as
    // another line, so it is refused by the comparison with the print.
    private static string Parameters(ActivatedAbilityDef frame)
    {
        var effect = (EffectDef.LookAndTakeToHand)frame.Effect;
        var mana = frame.Costs.OfType<CostDef.Mana>().SingleOrDefault()?.Cost ?? "";
        var flags = (frame.Costs.Any(c => c is CostDef.TapSelf) ? "T" : "")
            + (frame.Costs.Any(c => c is CostDef.SacrificeSelf) ? "S" : "");
        return $"{mana};{flags};{effect.Count.ToString(CultureInfo.InvariantCulture)};{LookAndTakePhrase.LegacyWords(effect.What)}";
    }

    private static ActivatedAbilityDef? FrameOf(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || reading.Parameters.Split(';') is not [var mana, var flags, var number, var kind]
            || flags is not ("" or "T" or "S" or "TS")
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || CardKindPhrase.Read($"{LineText.Article(kind)} {kind}") is not { } what
            || !LookAndTakePhrase.HasLegacyKind(what)) return null;
        var effect = new EffectDef.LookAndTakeToHand(count, what);
        var costs = new List<CostDef>();
        if (mana.Length > 0)
        {
            if (!PayAndTapTargetFamily.IsManaCost(mana)) return null;
            costs.Add(new CostDef.Mana(mana));
        }
        if (flags.Contains('T')) costs.Add(new CostDef.TapSelf());
        if (flags.Contains('S')) costs.Add(CostDef.SacrificeSelf.ThisArtifact);
        var frame = new ActivatedAbilityDef(new Seq<CostDef>(costs), default, effect, TimingDef.AnyTime);
        return Supports(frame) && Parameters(frame) == reading.Parameters ? frame : null;
    }

    private static bool Supports(ActivatedAbilityDef frame) =>
        frame is { Targets.Count: 0, FlavorWord: null, Boast: false, MaxSpeed: false, ActivatedFrom: null, CostsLess: null,
            Effect: EffectDef.LookAndTakeToHand { Count: > 1, OnMiss: null, Reveals: false, AnyOrder: false, Then: false, ThatCard: false } effect }
        && frame.Timing == TimingDef.AnyTime && LookAndTakePhrase.HasLegacyKind(effect.What)
        && LookAndTakePhrase.Print(effect) is not null
        && frame.Costs.Count > 0 && frame.Costs.All(cost => cost is CostDef.TapSelf
            || cost is CostDef.Mana mana && ManaCostFamily.IsFixedCost(mana.Cost)
            || cost is CostDef.SacrificeSelf { PrintedReference: ArtifactSacrificeDrawFamily.ThisArtifact });

    private static string Print(ActivatedAbilityDef frame) => ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(),
        static (effect, _) => LookAndTakePhrase.Print((EffectDef.LookAndTakeToHand)effect)!);
}
