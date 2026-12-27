using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Game;

namespace Majik.Core.CardData.SpellTemplates.Templates.Damage;

/// <summary>The legacy binder for literal counts such as "one, two, or three targets".
/// Fixed totals among any number of targets belong to the typed spell instruction row.</summary>
public sealed class DamageDividedTemplate : ISpellTemplate
{
    private static readonly Regex FoldedPattern = new(
        @"~\s+deals\s+n\s+damage\s+divided\s+as\s+you\s+choose\s+among\s+(?<cap>(?:one|two|three)(?:[ ,]+(?:or\s+)?(?:one|two|three))*)\s+(target|targets)\b",
        RegexOptions.IgnoreCase);

    // Unfolded N-extraction. Re-anchors on the same stem and pulls the
    // integer that the fold replaced with "n".
    private static readonly Regex NExtract = new(
        @"~\s+deals\s+(?<n>\d+)\s+damage\s+divided",
        RegexOptions.IgnoreCase);

    public int Priority => 55;
    public string Name => "DamageDivided";
    public BotIntent Intent => BotIntent.Burn | BotIntent.Removal;

    public SpellDefinition? TryBind(SpellBindContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var folded = ctx.TextFolded;
        var fm = FoldedPattern.Match(folded);
        if (!fm.Success) return null;

        var nm = NExtract.Match(ctx.Text);
        if (!nm.Success || !int.TryParse(nm.Groups["n"].Value, out var n) || n <= 0) return null;

        var max = CapToMax(fm.Groups["cap"].Value);
        return DamageSpellFactory.DamageDividedAmongAnyTargetsSpell(
            n, max, ctx.Resolver, ctx.Replacements, ctx.Caster, ctx.EventBus, ctx.Stack);
    }

    private static int CapToMax(string capWord)
    {
        var w = capWord.ToLowerInvariant();
        if (w.Contains("three")) return 3;
        if (w.Contains("two")) return 2;
        return 1;
    }
}
