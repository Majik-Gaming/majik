using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.CardData.SpellTemplates.Templates.Search;

/// <summary>Legacy binder for a generic search that puts its finds into hand (CR 701.23).</summary>
public sealed class GenericTutorTemplate : ISpellTemplate
{
    public IReadOnlyList<Regex> ImpliedText { get; } = SpellTemplateCoverage.Implied(
        @"reveal\s+(?:it|that\s+card|them|those\s+cards),",
        @"(?:then\s+)?shuffle(?:\s+your\s+library)?\.");

    public int Priority => 10;
    public string Name => "GenericTutor";
    public BotIntent Intent => BotIntent.Tutor;

    public SpellDefinition? TryBind(SpellBindContext ctx) => SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText) =>
        TutorTemplateWords.Extract(oracleText, qualified: false);

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx) =>
        TutorTemplateWords.Bind(@params, ctx);
}
