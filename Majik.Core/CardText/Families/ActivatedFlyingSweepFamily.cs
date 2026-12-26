using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed-cost damage activations that select creatures by their effective flying status.</summary>
public sealed class ActivatedFlyingSweepFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "activated-flying-sweep";
    private const string Self = "this creature deals ";
    private const string DamageTo = " damage to ";

    public ActivatedFlyingSweepFamily() : base(FamilyName, "CR 113.7a", "CR 120.1", "CR 120.4", "CR 602.2b", "CR 608.2c") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349071565" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith('{') || !text.Contains(": This creature deals ", StringComparison.Ordinal)
            || card is not { Faces.Count: 0, Layout: null or "normal" } || !LineText.IsA(card, "Creature")
            || ReadFrame(text) is null) return null;
        return new(Name, text);
    }

    protected override string? PrintLine(LineReading reading) =>
        ReadFrame(reading) is { } frame ? Print(frame) : null;

    public override Seq<Layers.AbilityDef>? Define(LineReading reading) =>
        ReadFrame(reading) is { } frame ? Seq.Of<Layers.AbilityDef>(frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(Layers.AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Supports(frame) ? Print(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(Layers.AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || !Supports(frame) || frame.Costs[0] is not CostDef.Mana mana) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return frame.Effect.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Activated(static costs => costs.Mana({DefinitionLiterals.Literal(mana.Cost)}), static _ => {{ }},\n            {source})",
                [.. writer.Namespaces])
            : null;
    }

    private static ActivatedAbilityDef? ReadFrame(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? ReadFrame(reading.Parameters) : null;

    private static ActivatedAbilityDef? ReadFrame(string text) =>
        ActivatedFrameFamily.Read(new Phrase(text), Grammar.Engine.Start(), static (effect, _) => ReadDamage(effect.Text)) is { } frame
        && Supports(frame) && Print(frame) == text ? frame : null;

    private static EffectDef.DealDamage? ReadDamage(string text)
    {
        if (!text.StartsWith(Self, StringComparison.OrdinalIgnoreCase)) return null;
        var split = text.IndexOf(DamageTo, Self.Length, StringComparison.Ordinal);
        if (split < 0 || !int.TryParse(text.AsSpan(Self.Length, split - Self.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out var amount) || amount <= 0) return null;
        var words = text[(split + DamageTo.Length)..];
        return IsFlyingGroup(words) && AffectedGroupFamily.ReadSweepGroup(words) is { } group
            ? new(group, QuantityDef.Of(amount)) { PrintedSource = "this creature" } : null;
    }

    private static bool IsFlyingGroup(string? words) => words is "each creature with flying" or "each creature without flying"
        or "each other creature with flying" or "each other creature without flying";

    private static bool Supports(ActivatedAbilityDef frame) => frame is
    {
        Costs: [CostDef.Mana mana], Targets.Count: 0, FlavorWord: null, Boast: false, MaxSpeed: false, ActivatedFrom: null, CostsLess: null,
        Effect: EffectDef.DealDamage
        {
            Recipient: Affected.Each group, Amount: QuantityDef.Fixed { Value: > 0 }, Players: DamagedPlayers.None,
            Dealer: null, TrampleExcessToController: false, PrintedSource: "this creature",
        },
    } && frame.Timing == TimingDef.AnyTime && ManaCostFamily.IsFixedCost(mana.Cost)
        && AffectedGroupFamily.PrintSweepGroup(group) is { } words && IsFlyingGroup(words)
        && AffectedGroupFamily.ReadSweepGroup(words) == group;

    private static string Print(ActivatedAbilityDef frame) => ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(),
        static (effect, _) =>
        {
            if (effect is not EffectDef.DealDamage { Recipient: Affected.Each group, Amount: QuantityDef.Fixed { Value: var amount } })
                throw new InvalidOperationException("The activation must deal fixed damage to a creature group.");
            return Self + DefinitionLiterals.Number(amount) + DamageTo + AffectedGroupFamily.PrintSweepGroup(group);
        });
}
