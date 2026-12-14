using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.SpellTemplates.Templates.Control;

/// <summary>
/// "[Types] you control don't untap during your next untap step" and "[types]
/// target player / opponent controls don't untap during that player's next untap
/// step" (CR 502.3, 611.2c): the types and the player are read from the text,
/// and the untap step asks who controls what.
/// </summary>
public sealed class SkipNextUntapStepTemplate : ISpellTemplate
{
    private const string Type = @"(?:artifacts|creatures|enchantments|lands|planeswalkers)";
    private const string Does = @"\s+don'?t\s+untap\s+during\s+";
    private const string NextStep = @"\s+next\s+untap\s+step\b";

    private static readonly Regex Pattern = new(
        @"\b(?<types>" + Type + @"(?:(?:\s*,\s*(?:and\s+)?|\s+and\s+)" + Type + @")*)(?:"
        + @"\s+(?<who>you)\s+control" + Does + "your" + NextStep
        + @"|\s+target\s+(?<who>player|opponent)\s+controls" + Does + @"(?:that\s+player'?s|their)" + NextStep
        + "|" + Does + @"target\s+(?<who>player|opponent)'?s" + NextStep
        + ")",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string TypesKey = "types";
    private const string WhoKey = "who";

    public int Priority => 50;
    public string Name => "SkipNextUntapStep";
    public BotIntent Intent => BotIntent.Removal;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText)
    {
        var m = Pattern.Match(oracleText);
        if (!m.Success) return null;
        var types = Regex.Matches(m.Groups["types"].Value, Type, RegexOptions.IgnoreCase)
            .Select(t => Enum.Parse<CardType>(t.Value[..^1], ignoreCase: true));
        return new Dictionary<string, string>
        {
            [TypesKey] = string.Join(',', types),
            [WhoKey] = m.Groups["who"].Value.ToLowerInvariant(),
        };
    }

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx)
    {
        var types = new Seq<CardType>(@params[TypesKey].Split(',').Select(Enum.Parse<CardType>));
        var spell = @params[WhoKey] switch
        {
            "you" => new SpellDef(Seq.Of<TargetSpec>(), new EffectDef.SkipNextUntapStep(null, types)),
            var who => new SpellDef(
                Seq.Of(who == "opponent" ? TargetSpec.Opponent() : TargetSpec.Player()),
                new EffectDef.SkipNextUntapStep(0, types)),
        };
        return spell.ToSpellDefinition(ctx.Card, ctx.Entity.Name, ctx.Entity.ManaCost);
    }
}
