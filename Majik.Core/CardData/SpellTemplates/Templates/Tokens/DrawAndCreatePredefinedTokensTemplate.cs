using System.Globalization;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardData.SpellTemplates.Templates.Tokens;

/// <summary>A fixed draw followed by fixed predefined token creation in one sentence (CR 121.2, 608.2c, 701.7a).</summary>
public sealed class DrawAndCreatePredefinedTokensTemplate : ISpellTemplate
{
    public int Priority => 210;
    public string Name => "DrawAndCreatePredefinedTokens";
    public BotIntent Intent => BotIntent.Draw | BotIntent.Token;

    public SpellDefinition? TryBind(SpellBindContext ctx) => SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText)
    {
        if (!oracleText.StartsWith("Draw ", StringComparison.Ordinal) || !oracleText.EndsWith('.')) return null;
        const string conjunction = " and ";
        var join = oracleText.IndexOf(conjunction, StringComparison.Ordinal);
        if (join < 0 || FixedDraw.Read(oracleText[..join] + ".") is not { } draws) return null;

        // Both sides must be whole instructions. Extra text and other conjunctions stay with the general composer.
        var creation = oracleText[(join + conjunction.Length)..^1];
        if (!creation.StartsWith("create ", StringComparison.Ordinal)
            || Grammar.Engine.Start().Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, new Phrase(creation))
                is not { Count: QuantityDef.Fixed count, Investigate: false } tokens)
            return null;

        return new Dictionary<string, string>
        {
            ["draw"] = draws.ToString(CultureInfo.InvariantCulture),
            ["count"] = count.Value.ToString(CultureInfo.InvariantCulture),
            ["token"] = tokens.Token.Name,
            ["tapped"] = tokens.Tapped ? "1" : "0",
        };
    }

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> parameters, SpellBindContext ctx)
    {
        var draws = QuantityDef.Of(int.Parse(parameters["draw"], CultureInfo.InvariantCulture));
        var count = QuantityDef.Of(int.Parse(parameters["count"], CultureInfo.InvariantCulture));
        var effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Draw(draws),
            new EffectDef.CreatePredefinedTokens(count, PredefinedToken.Named(parameters["token"]), parameters["tapped"] == "1")));
        return new SpellDef(Seq<TargetSpec>.Empty, effect)
            .ToSpellDefinition(ctx.Card, ctx.Entity.Name, ctx.Entity.ManaCost);
    }
}
