using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Core.CardData.SpellTemplates.Templates.Bespoke;

/// <summary>CR 615.1. The legacy binder's no-target path uses the same printed match and shield as definitions.</summary>
public sealed class TurnDamageTemplate : ISpellTemplate
{
    public int Priority => 80;
    public string Name => "TurnDamagePrevention";
    public BotIntent Intent => BotIntent.Protection;
    public bool CanBind(SpellBindContext ctx) => ctx.Replacements is not null;
    public SpellDefinition? TryBind(SpellBindContext ctx) => SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText) =>
        Read(oracleText) is not null ? new Dictionary<string, string> { ["instruction"] = oracleText } : null;

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> parameters, SpellBindContext ctx)
    {
        var match = parameters.TryGetValue("instruction", out var instruction) ? Read(instruction) : null;
        if (match is null) throw new ArgumentException("Expected one damage prevention instruction.", nameof(parameters));
        return new SpellDef(default, new EffectDef.PreventAllDamageThisTurn(match))
            .ToSpellDefinition(ctx.Card, ctx.Entity.Name, manaCost: null, builtFor: ctx.Caster);
    }

    private static DamageMatch? Read(string oracleText)
    {
        var text = oracleText.Trim();
        if (!text.StartsWith(DamageMatchPhrase.Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var grammar = Grammar.Engine.Start();
        var words = char.ToLowerInvariant(text[0]) + text[1..];
        if (DamageMatchPhrase.Read(new Phrase(words), grammar) is not { Match: { } match } || grammar.Targets.Count != 0)
            return null;

        // Keep the legacy routes for Fog and prevention for players or controlled permanents.
        // The full damage instruction is available through definitions.
        return match switch
        {
            { Kind: DamageKind.Combat, From.Kind: DamageEndpointKind.Any,
                To.Kind: DamageEndpointKind.Any or DamageEndpointKind.Players } => match,
            { Kind: DamageKind.Combat, RequiresCreatureSource: true, To.Kind: DamageEndpointKind.Any } => match,
            { Kind: DamageKind.Any, From.Kind: DamageEndpointKind.Any, To.Kind: DamageEndpointKind.YouAndFiltered } => match,
            _ => null,
        };
    }
}
