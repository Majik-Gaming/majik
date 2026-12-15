using System.Text.RegularExpressions;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Game;

using Majik.Core.Cards;
namespace Majik.Core.CardData.SpellTemplates.Templates.Resource;

public sealed class DrawCardsTemplate : ISpellTemplate
{
    private static readonly Regex Pattern = new(
        @"draw\s+(?<n>\d+|a|one|two|three|four|five|six|seven)\s+cards?",
        RegexOptions.IgnoreCase);

    internal const string TemplateName = "DrawCards";

    internal static bool IsWholeInstruction(string paragraph)
    {
        var line = CardText.LineText.Bare(paragraph);
        var match = Pattern.Match(line);
        return line.EndsWith('.') && match.Success && match.Index == 0 && match.Length == line.Length - 1;
    }

    public int Priority => 50;
    public string Name => TemplateName;
    public BotIntent Intent => BotIntent.Draw;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText)
    {
        var m = Pattern.Match(oracleText);
        return m.Success
            ? new Dictionary<string, string> { ["n"] = m.Groups["n"].Value }
            : null;
    }

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx) =>
        ResourceSpellFactory.DrawNSpell(
            SpellTemplateHelpers.WordToInt(@params["n"]), ctx.Caster);
}
