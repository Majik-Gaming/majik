using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>One printed spell paragraph creates tokens for current attackers, then prevents the turn's non-Spider combat damage.</summary>
public sealed class AttackerCountTokensAndPreventionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attacker-count-tokens-and-prevention";
    private const string Text = "Create X 1/2 green Spider creature tokens with reach, where X is the number of creatures attacking you. "
        + "Prevent all combat damage that would be dealt this turn by non-Spider creatures.";
    private static readonly LineReading Reading = new(FamilyName, "attacking-you;1;2;green;spider;reach;non-spider-combat;this-turn");
    private static readonly SpellDef Frame = new(default, new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.CreateCreatureTokens(new QuantityDef.CreaturesAttackingYou(), 1, 2,
            ManaColor.Green, Seq.Of(CardSubtype.Spider), Seq.Of("Reach")),
        new EffectDef.PreventAllDamageThisTurn(new DamageMatch(
            new(DamageEndpointKind.Filtered, Targeting.ObjectFilter.Is(CardType.Creature) & !Targeting.ObjectFilter.Is(CardSubtype.Spider)),
            DamageEndpoint.Any, DamageKind.Combat)))));

    public AttackerCountTokensAndPreventionFamily() : base(FamilyName, "CR 109.5", "CR 111.3", "CR 107.3c",
        "CR 506.4", "CR 508.1b", "CR 508.4", "CR 510.2", "CR 514.2", "CR 608.2c", "CR 608.2h", "CR 615.1", "CR 701.7a")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348936482", Form = ProofForm.Scenarios };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text == Text && printed.Face is null && card is { Faces.Count: 0, Layout: null or "normal" }
            && LineText.IsInstantOrSorcery(card) ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Text : null;

    public override SpellDef? DefineSpell(LineReading reading) => reading == Reading ? Frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } body
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {body})", [.. writer.Namespaces])
            : null;
    }
}
