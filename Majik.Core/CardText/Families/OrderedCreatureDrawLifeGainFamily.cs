using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>Two spell paragraphs which count controlled creatures for a draw, then
/// count qualifying creatures separately for one life gain (CR 119.9, 121.2, 608.2c, 608.2h).</summary>
public sealed class OrderedCreatureDrawLifeGainFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "ordered-creature-draw-life-gain";
    private const string DrawPrefix = "Draw a card for ";
    private const string GainPrefix = "Ferocious — You gain ";
    private const string DrawPartition = "draw";
    private const string GainPartition = "gain;4;power-at-least-4";
    private const int LifePerCreature = 4;
    private const int MinimumPower = 4;

    private static readonly ObjectFilter ControlledCreatures = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
    private static readonly Affected.Each DrawGroup = Group(ControlledCreatures);
    private static readonly Affected.Each GainGroup = Group(ControlledCreatures & ObjectFilter.PowerAtLeast(MinimumPower));
    private static readonly EffectDef.Draw Draw = new(new QuantityDef.CountOf(DrawGroup));
    private static readonly EffectDef.GainLife Gain = new(new QuantityDef.Scaled(new QuantityDef.CountOf(GainGroup), LifePerCreature));

    private static readonly Lazy<(string Draw, string Gain)> Wording = new(() =>
    {
        var grammar = Grammar.Engine.Start();
        return ($"{DrawPrefix}{grammar.Render(NodeKind.Filter, DrawGroup)}.",
            $"{GainPrefix}{DefinitionLiterals.Number(LifePerCreature)} life for {grammar.Render(NodeKind.Filter, GainGroup)}.");
    });

    public OrderedCreatureDrawLifeGainFamily()
        : base(FamilyName, "CR 119.9", "CR 121.2", "CR 207.2c", "CR 608.2c", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348878421" };

    private static Affected.Each Group(ObjectFilter filter) => new(Selector.Permanents(filter), distributive: true);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if ((!text.StartsWith(DrawPrefix, StringComparison.Ordinal) && !text.StartsWith(GainPrefix, StringComparison.Ordinal))
            || card is not { Faces.Count: 0, Layout: null or "normal" } || !LineText.HasOneFace(card)
            || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            || printed.Source?.Lines is not [_, { Face: null } draw, { Face: null } gain]
            || !LineText.IsUnconditional(draw) || !LineText.IsUnconditional(gain)
            || draw.RecordText != Wording.Value.Draw || gain.RecordText != Wording.Value.Gain)
            return null;

        return new LineReading(Name, printed.Number == draw.Number ? DrawPartition : GainPartition);
    }

    protected override string? PrintLine(LineReading reading) => Partition(reading) switch
    {
        DrawPartition => Wording.Value.Draw,
        GainPartition => Wording.Value.Gain,
        _ => null,
    };

    private static string? Partition(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? reading.Parameters : null;

    public override SpellDef? DefineSpell(LineReading reading) => Partition(reading) switch
    {
        DrawPartition => new(default, Draw),
        GainPartition => new(default, Gain),
        _ => null,
    };

    internal static bool CanCompose(EffectDef first, EffectDef second) => first == Draw && second == Gain;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets.Count != 0 || (spell.Effect != Draw && spell.Effect != Gain
            && (spell.Effect is not EffectDef.Sequence { Steps: [var first, var second] } || !CanCompose(first, second))))
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }
}
