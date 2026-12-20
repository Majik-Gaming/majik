using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The whole spell that produces red mana for the opponents' tapped lands when it resolves.</summary>
public sealed class ManaFromTappedOpponentLandsFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "mana-from-tapped-opponent-lands";
    private const string Text = "Add {R} for each tapped land your opponents control.";
    private static readonly LineReading Reading = new(FamilyName, "red");
    private static readonly SpellDef Frame = new(default, new EffectDef.AddMana(ManaColor.Red, new QuantityDef.CountOf(
        new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.Tapped & ObjectFilter.AnOpponentControls)))));

    public ManaFromTappedOpponentLandsFamily() : base(FamilyName, "CR 102.2", "CR 102.4", "CR 106.3", "CR 106.4", "CR 608.2h") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349152073",
            Wordings = ["an opponent"],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text == Text && printed.Face is null && card is { Faces.Count: 0, Layout: null or "normal" }
            && LineText.IsInstantOrSorcery(card) ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Text : null;

    public override SpellDef? DefineSpell(LineReading reading) => reading == Reading ? Frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{}},\n    {effect})", [.. writer.Namespaces])
            : null;
    }
}
