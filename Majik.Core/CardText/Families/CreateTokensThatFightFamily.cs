using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The ordinary spell paragraph that creates Phyrexian Beast tokens for opposing creatures
/// and instructs the created tokens to fight those creatures (CR 111.1, 608.2c, 701.14).</summary>
public sealed class CreateTokensThatFightFamily()
    : WholeLineFamily(FamilyName, "CR 111.1", "CR 400.7", "CR 608.2c", "CR 701.14"), IAbilitySourceWriter
{
    public const string FamilyName = "create-tokens-that-fight";
    private const string Parameters = "opposing-creatures;phyrexian-beast";
    private const string Text = "For each creature your opponents control, create a 4/4 green Phyrexian Beast creature token. "
        + "Each of those tokens fights a different one of those creatures.";

    private static readonly EffectDef.CreateTokensThatFight Effect = new(
        new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls)),
        4, 4, ManaColor.Green, Seq.Of(CardSubtype.Phyrexian, CardSubtype.Beast));

    internal static bool Supports(EffectDef.CreateTokensThatFight effect) => effect == Effect;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        card.Faces.Count == 0 && printed.Face is null && LineText.IsInstantOrSorcery(card) && LineText.Bare(text) == Text
            ? new LineReading(FamilyName, Parameters)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameters, Self: null, Rest: null } ? Text : null;

    public override SpellDef? DefineSpell(LineReading reading) => PrintLine(reading) is not null ? new(default, Effect) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets.Count != 0 || spell.Effect != Effect) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }
}
