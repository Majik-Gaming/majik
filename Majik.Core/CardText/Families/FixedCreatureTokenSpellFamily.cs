using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A spell whose entire instruction creates one to four identical creature tokens.</summary>
public sealed class FixedCreatureTokenSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "fixed-creature-token-spell";

    public FixedCreatureTokenSpellFamily() : base(FamilyName, "CR 111.2", "CR 111.4", "CR 608.2c", "CR 614.16", "CR 701.7a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349056096" };

    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith("Create ", StringComparison.Ordinal) || card is not { Faces.Count: 0, Layout: null or "normal" }
            || !LineText.IsInstantOrSorcery(card) || ReadEffect(text) is null) return null;
        return new(Name, text);
    }

    protected override string? PrintLine(LineReading reading) =>
        ReadEffect(reading) is { } tokens ? Print(tokens) : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        ReadEffect(reading) is { } tokens ? new(default, tokens) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.CreateCreatureTokens tokens } || !Supported(tokens)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return tokens.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {source})", [.. writer.Namespaces])
            : null;
    }

    private static EffectDef.CreateCreatureTokens? ReadEffect(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? ReadEffect(reading.Parameters) : null;

    private static EffectDef.CreateCreatureTokens? ReadEffect(string text) =>
        text.EndsWith('.') && Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect, new Phrase(text[..^1]))
            is EffectDef.CreateCreatureTokens tokens && Supported(tokens) && Print(tokens) == text ? tokens : null;

    private static bool Supported(EffectDef.CreateCreatureTokens tokens) =>
        tokens is { Count: QuantityDef.Fixed, Subtypes.Count: 1, Keywords: [] or ["Flying"], Abilities.Count: 0 }
        && CreatureTokenEffectFamily.CanWrite(tokens);

    private static string Print(EffectDef.CreateCreatureTokens tokens)
    {
        var body = Grammar.Engine.Start().Render<EffectDef>(NodeKind.Effect, tokens);
        return $"{char.ToUpperInvariant(body[0])}{body[1..]}.";
    }
}
