using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A tap and fixed source-counter payment followed by a draw (CR 118.3, 602.2b, 601.2h, 121.1).
/// This whole-line proof covers one gold counter from the artifact and an unrestricted draw of one card.
/// </summary>
public sealed class SourceCounterDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "source-counter-draw";
    private const string Artifact = "this artifact";
    private const string Gold = "gold";
    private static readonly ActivatedAbilityDef DrawForGold = new(
        Seq.Of<CostDef>(new CostDef.TapSelf(), new CostDef.RemoveCounters(CounterType.Gold, 1, Artifact)),
        [], new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime);

    public SourceCounterDrawFamily() : base(FamilyName, "CR 118.3", "CR 122.5", "CR 201.5", "CR 601.2h", "CR 602.2b", "CR 121.1") =>
        Info = Info with { Item = "Majik-Gaming/majik#6339", Form = ProofForm.Scenarios };

    // Both the whole-line reader and the binder have verified the printed occurrence.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, PrintedLine printed)
    {
        var text = printed.Text;
        if (!text.StartsWith("{T}, Remove ", StringComparison.Ordinal)
            || !text.EndsWith(": Draw a card.", StringComparison.Ordinal)
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Artifact")
            || printed.Face is not null) return null;
        var frame = ActivatedFrameFamily.Read(new Phrase(text, card), Grammar.Engine.Start(card), static (effect, grammar) =>
            effect.Text == "Draw a card" ? grammar.Read<EffectDef>(NodeKind.Effect, effect with { Text = "draw a card" }) : null);
        return frame is not null && frame == DrawForGold && text == RenderFrame(frame) ? frame : null;
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        ReadFrame(card, printed) is not null ? new LineReading(Name, Gold, Artifact) : null;

    protected override string? SelfOf(CardEntity? card) => Artifact;

    private bool IsOwn(LineReading reading) => reading is { Parameters: Gold, Self: Artifact, Rest: null } && reading.Family == Name;

    protected override string? PrintLine(LineReading reading) => IsOwn(reading) ? RenderFrame(DrawForGold) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        IsOwn(reading) ? Seq.Of<AbilityDef>(DrawForGold) : null;

    private static string RenderFrame(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || frame != DrawForGold) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, namespaces)).ToArray();
        if (costs.Any(cost => cost is null)) return null;
        return new AbilitySourceCall($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}), "
            + "[], new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime))", [.. namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && frame == DrawForGold ? RenderFrame(frame) : null;
}
