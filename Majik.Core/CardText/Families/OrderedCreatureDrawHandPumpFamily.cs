using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A whole spell that draws for controlled creatures with power 4 or greater, then
/// uses the resulting hand size for a temporary boost to all controlled creatures (CR 608.2c, 608.2h).</summary>
public sealed class OrderedCreatureDrawHandPumpFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "ordered-creature-draw-hand-pump";

    private const string DrawStart = "Draw a card for ";
    private const string Partition = "power-at-least-4;hand-size";

    private static readonly ObjectFilter ControlledCreatures = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
    private static readonly Affected.Each DrawGroup = new(
        Selector.Permanents(ControlledCreatures & ObjectFilter.PowerAtLeast(4)), distributive: true);
    private static readonly Affected.Each PumpGroup = new(Selector.Permanents(ControlledCreatures));

    private static readonly SpellDef Frame = new(default, new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.Draw(new QuantityDef.CountOf(DrawGroup)),
        new EffectDef.WhereX(new QuantityDef.HandSize(), EffectDef.Pump(PumpGroup, QuantityDef.AnnouncedX, QuantityDef.AnnouncedX)))));

    private static readonly Lazy<string> Wording = new(() =>
    {
        var grammar = Grammar.Engine.Start();
        return $"{DrawStart}{grammar.Render(NodeKind.Filter, DrawGroup)}. "
            + $"Then {grammar.Render(NodeKind.Filter, PumpGroup)} get +X/+X until end of turn, where X is the number of cards in your hand.";
    });

    public OrderedCreatureDrawHandPumpFamily()
        : base(FamilyName, "CR 121.2", "CR 402.1", "CR 514.2", "CR 608.2c", "CR 608.2h", "CR 611.2c", "CR 611.2d")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348767951" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.StartsWith(DrawStart, StringComparison.Ordinal) && text == Wording.Value
        && card is { Faces.Count: 0, Layout: null or "normal" } && LineText.IsInstantOrSorcery(card)
        && LineText.UnconditionalParagraph(card, text) is { Face: null }
            ? new LineReading(Name, Partition) : null;

    private static bool IsPartition(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Partition, Self: null, Rest: null };

    protected override string? PrintLine(LineReading reading) => IsPartition(reading) ? Wording.Value : null;

    public override SpellDef? DefineSpell(LineReading reading) => IsPartition(reading) ? Frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }
}
