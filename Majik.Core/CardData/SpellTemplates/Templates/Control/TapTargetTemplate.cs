using System.Text.RegularExpressions;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Game;

using Majik.Core.Cards;
namespace Majik.Core.CardData.SpellTemplates.Templates.Control;

public sealed class TapTargetTemplate : ISpellTemplate
{
    // Accepts:
    //   "tap target <noun>" (single)
    //   "tap up to N target <noun>s" (Frost Breath, Send to Sleep)
    //   "tap N target <noun>s" (Blinding Beam's "two creatures")
    //   "tap X target <noun>s" (Icy Blast, Winter Blast)
    //   "tap one or two target <noun>s" (Broken Dam, Succumb to the Cold)
    // Optional modifier word before the noun (untapped/attacking/etc).
    //
    // "without flying" is not bound: the stub's target request cannot say it.
    // v1 stub taps ONE chosen target regardless of "up to N" wording —
    // multi-target lossy. The bound spell still resolves with the
    // load-bearing tap effect.
    private const string OpponentQualifier = " an opponent controls";

    private static readonly Regex Pattern = new(
        @"\btap\s+(?:(?:up\s+to\s+)?(?:one|two|three|four|five|six|seven|eight|nine|ten|x)\s+|one\s+or\s+two\s+)?target\s+(?:[\w-]+\s+)?(?<kind>permanent|creature|artifact|land|enchantment|planeswalker)s?\b(?!\s+without\s+flying)(?<opponent>\s+an\s+opponent\s+controls\b)?",
        RegexOptions.IgnoreCase);

    public int Priority => 50;
    public string Name => "TapTarget";
    public BotIntent Intent => BotIntent.Removal;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText)
    {
        var m = Pattern.Match(oracleText);
        return m.Success
            ? new Dictionary<string, string>
            {
                ["kind"] = m.Groups["kind"].Value,
                ["qualifier"] = m.Groups["opponent"].Success ? OpponentQualifier : ""
            }
            : null;
    }

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx)
    {
        // Older compiled arguments only store the noun. The controller restriction is part of the target (CR 115.1a).
        if (!@params.TryGetValue("qualifier", out var qualifier))
            qualifier = Pattern.Match(ctx.RawText).Groups["opponent"].Success ? OpponentQualifier : "";
        return ControlSpellFactory.TapTargetSpell(ctx.Resolver, $"target {@params["kind"]}{qualifier}");
    }
}
