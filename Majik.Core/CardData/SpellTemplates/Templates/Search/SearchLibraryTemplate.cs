using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Game;

using Majik.Core.Cards;
namespace Majik.Core.CardData.SpellTemplates.Templates.Search;

public sealed class SearchLibraryTemplate : ISpellTemplate
{
    /// <summary>#3538 — the search reveals the card if told to, puts it into its controller's hand and shuffles (SearchSpellFactory.SearchLibrarySpell).</summary>
    public IReadOnlyList<System.Text.RegularExpressions.Regex> ImpliedText { get; } = SpellTemplateCoverage.Implied(
        @"reveal\s+(?:it|that\s+card|them|those\s+cards),",
        @"put\s+(?:it|that\s+card)\s+into\s+your\s+hand,",
        @"(?:then\s+)?shuffle(?:\s+your\s+library)?\.");

    public int Priority => 10;
    public string Name => "SearchLibrary";
    public BotIntent Intent => BotIntent.Tutor;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText) =>
        TutorTemplateWords.Extract(oracleText, qualified: true);

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx) =>
        @params.ContainsKey("search") ? TutorTemplateWords.Bind(@params, ctx)
            : SearchSpellFactory.SearchLibrarySpell(ctx.Caster, @params["kind"], SearchSpellFactory.RevealReason(ctx));
}
