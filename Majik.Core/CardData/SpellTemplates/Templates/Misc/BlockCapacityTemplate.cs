using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.SpellTemplates.Templates.Misc;

/// <summary>CR 608.2b–c, 611.2. A target creature can block extra attackers this turn.</summary>
public sealed partial class BlockCapacityTemplate : ISpellTemplate
{
    [GeneratedRegex(@"^(?:(?<untap>Untap target creature\. It)|Target creature)(?: gets \+(?<p>[0-9]+)/\+(?<t>[0-9]+) until end of turn and)? can block (?:(?<one>an additional creature)|any number of creatures) this turn\.$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public int Priority => 210;
    public string Name => "BlockCapacity";
    public BotIntent Intent => BotIntent.Buff | BotIntent.CombatTrick;

    public SpellDefinition? TryBind(SpellBindContext ctx) => SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText)
    {
        if (!oracleText.EndsWith("creature this turn.", StringComparison.OrdinalIgnoreCase)
            && !oracleText.EndsWith("creatures this turn.", StringComparison.OrdinalIgnoreCase)) return null;
        var match = Printed().Match(oracleText);
        if (!match.Success) return null;
        return new Dictionary<string, string>
        {
            ["untap"] = match.Groups["untap"].Success ? "1" : "0",
            ["additional"] = match.Groups["one"].Success ? "1" : "unlimited",
            ["p"] = match.Groups["p"].Success ? match.Groups["p"].Value : "0",
            ["t"] = match.Groups["t"].Success ? match.Groups["t"].Value : "0",
        };
    }

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> parameters, SpellBindContext ctx)
    {
        int? additional = parameters["additional"] == "unlimited" ? null : ReadInt(parameters["additional"]);
        var power = ReadInt(parameters["p"]);
        var toughness = ReadInt(parameters["t"]);
        var target = new Affected.Target(0);
        var steps = new List<EffectDef>();
        if (parameters["untap"] == "1") steps.Add(new EffectDef.Untap(target));
        if (power != 0 || toughness != 0)
            steps.Add(EffectDef.Pump(target, new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness)));
        steps.Add(new EffectDef.BlockCapacityThisTurn(target, additional));
        var effect = steps.Count == 1 ? steps[0] : new EffectDef.Sequence(new Seq<EffectDef>(steps));
        return new SpellDef(Seq.Of(TargetSpec.Creature()), effect)
            .ToSpellDefinition(ctx.Card, ctx.Entity.Name, ctx.Entity.ManaCost);
    }

    private static int ReadInt(string value) => int.Parse(value, CultureInfo.InvariantCulture);
}
