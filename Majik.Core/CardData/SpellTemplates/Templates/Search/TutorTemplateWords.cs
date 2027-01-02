using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.SpellTemplates.Templates.Search;

internal static class TutorTemplateWords
{
    internal static IReadOnlyDictionary<string, string>? Extract(string text, bool qualified)
    {
        if (!text.StartsWith("search your library for ", StringComparison.OrdinalIgnoreCase) || !text.EndsWith('.'))
            return null;
        // Legacy binders also accept the exact two-sentence punctuation of the same operation.
        var words = text[..^1].Replace(" your hand. Then shuffle", " your hand, then shuffle", StringComparison.Ordinal)
            .Replace(", and put ", ", put ", StringComparison.Ordinal);
        return LandSearchEffectFamily.ReadLibrary(words) is { To: FoundLandsGo.IntoYourHand } search
            && (search.Finds != ObjectFilter.Any) == qualified
            ? new Dictionary<string, string> { ["search"] = words } : null;
    }

    internal static SpellDefinition Bind(IReadOnlyDictionary<string, string> parameters, SpellBindContext context)
    {
        var search = LandSearchEffectFamily.ReadLibrary(parameters["search"], context.Entity)
            ?? throw new ArgumentException("The search parameters require a complete search instruction.", nameof(parameters));
        return new SpellDef(Seq<TargetSpec>.Empty, search)
            .ToSpellDefinition(context.Card, context.Entity.Name, context.Entity.ManaCost, context.Caster);
    }
}
