using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observes the instruction using the printing and the state of the game before it resolves.</summary>
internal sealed partial record ColorChangeWitness(string Words, Match Change)
{
    private const string OneColor = "the color of your choice";
    private const string MultipleColors = "the color or colors of your choice";

    [GeneratedRegex(@"\bbecomes? (?<color>white|blue|black|red|green|colorless|the color(?: or colors)? of your choice)\b")]
    private static partial Regex ColorWords();

    [GeneratedRegex(@"\bgets? (?<power>[+-]\d+)/(?<toughness>[+-]\d+)\b")]
    private static partial Regex BoostWords();

    [GeneratedRegex(@"\bgains? (?<keyword>fear|flying|haste|shadow)\b")]
    private static partial Regex KeywordWords();

    [GeneratedRegex(@"\btarget (?<noun>.+?) (?:becomes?|gains?|gets?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TargetWords();

    internal static ColorChangeWitness? Read(string words) =>
        ColorWords().Match(words) is { Success: true } change ? new(words, change) : null;

    internal string? Target => TargetWords().Match(Words) is { Success: true } target ? target.Groups["noun"].Value : null;

    internal bool TargetsSpell => Target?.Contains("spell", StringComparison.Ordinal) == true;

    internal bool TargetsOnlySpell => TargetsSpell && Target != "spell or permanent";

    internal bool AddsColor => Words.Contains("in addition to", StringComparison.Ordinal);

    internal bool UntilCleanup => Words.Contains("until end of turn", StringComparison.OrdinalIgnoreCase);

    internal bool TargetsSeveral => Words.StartsWith("one or more", StringComparison.OrdinalIgnoreCase)
        || Words.StartsWith("any number", StringComparison.OrdinalIgnoreCase);

    private string Color => Change.Groups["color"].Value;

    internal IEnumerable<string> Mutations()
    {
        const string duration = " until end of turn";
        const string addition = " in addition to its other colors";
        var color = Change.Groups["color"];
        string WithColor(string other) => Words[..color.Index] + other + Words[(color.Index + color.Length)..];

        yield return WithColor(Color == "blue" ? "red" : "blue");
        if (Color is OneColor or MultipleColors)
            yield return WithColor(Color == OneColor ? MultipleColors : OneColor);
        else
        {
            yield return WithColor(OneColor);
            if (Color != "colorless" && !AddsColor) yield return WithColor("colorless");
        }

        yield return UntilCleanup ? Words.Replace(duration, "", StringComparison.Ordinal) : Words[..^1] + duration + ".";
        if (AddsColor) yield return Words.Replace(addition, "", StringComparison.Ordinal);
        var otherTarget = Target switch
        {
            "spell or permanent" or "permanent" or "artifact creature" => "creature",
            "creature" => "permanent",
            "creature you control" => "creature",
            "permanent you control" => "permanent",
            "instant or sorcery spell" => "spell",
            "spell" => "instant or sorcery spell",
            _ => null,
        };
        if (otherTarget is not null)
        {
            var noun = TargetWords().Match(Words).Groups["noun"];
            yield return Words[..noun.Index] + otherTarget + Words[(noun.Index + noun.Length)..];
        }
        if (Words.Contains("gains flying", StringComparison.Ordinal))
            yield return Words.Replace("gains flying", "gains haste", StringComparison.Ordinal);
        if (Words.Contains("gets +1/+1", StringComparison.Ordinal))
            yield return Words.Replace("gets +1/+1", "gets +2/+1", StringComparison.Ordinal);
    }

    internal ManaColor[] ChosenColors => Color switch
    {
        OneColor => [ManaColor.Red],
        MultipleColors => [ManaColor.Blue, ManaColor.Red],
        "colorless" => [],
        _ => [Enum.Parse<ManaColor>(Color, ignoreCase: true)],
    };

    internal void Queue(TestGame game, Player player)
    {
        if (Color == OneColor) InstructionGame.QueueColor(game, player);
        if (Color == MultipleColors) game.Script(player).QueueModes(1, 3);
    }

    internal void QueueMutantChoices(TestGame game, Player player)
    {
        // Mutants can ask a different color question. Answer it so the resulting colors decide the check.
        if (Color != OneColor)
        {
            var answer = Color == "red" ? "Blue" : "Red";
            game.Script(player).QueueChoice(options => [.. options.Where(option => option.ToString() == answer)]);
        }
        if (Color != MultipleColors) game.Script(player).QueueModes(1, 3);
    }

    internal static Spell PutSpell(TestGame game, Player player)
    {
        var fixture = CardDefinition.Instant("Color witness", "{U}")
            .Spell(_ => { }, new EffectDef.GainLife(new QuantityDef.Fixed(0))).Build();
        var card = game.Place(player, DefinitionBuild.Build(fixture, player), ZoneType.Hand);
        return CannotBeCounteredGames.Cast(game, player, card, "U", []).GetAwaiter().GetResult();
    }

    internal (Func<string> Seen, Func<int, string> Expected) Watch(object target)
    {
        IEnumerable<ManaColor> Colors() => target is Spell spell
            ? CurrentCharacteristics.Colors(spell) : CurrentCharacteristics.Colors((Card)target);
        static string List(IEnumerable<ManaColor> colors) => string.Join(",", colors.Order());
        var before = Colors().ToArray();
        var changed = AddsColor ? before.Union(ChosenColors).ToArray() : ChosenColors;
        if (target is not Permanent permanent) return (() => List(Colors()), times => List(times > 0 ? changed : before));

        var power = permanent.GetEffectivePower();
        var toughness = permanent.GetEffectiveToughness();
        var refBefore = permanent.Ref;
        var boost = BoostWords().Match(Words);
        var keyword = KeywordWords().Match(Words);
        var checksTapped = Words.Contains("tap that creature", StringComparison.OrdinalIgnoreCase);
        var untaps = Words.Contains("untap that creature", StringComparison.OrdinalIgnoreCase);
        var name = keyword.Success ? char.ToUpperInvariant(keyword.Groups["keyword"].Value[0]) + keyword.Groups["keyword"].Value[1..] : "";
        bool HasKeyword() => keyword.Success && CombatAbilities.HasKeyword(permanent, name);
        string Describe(IEnumerable<ManaColor> colors, int p, int t, bool hasKeyword, bool tapped) =>
            $"{List(colors)}|{p}/{t}|{hasKeyword}|{tapped}";
        var alreadyHasKeyword = HasKeyword();
        var alreadyTapped = checksTapped && permanent.IsTapped;
        var powerChange = boost.Success ? int.Parse(boost.Groups["power"].Value, CultureInfo.InvariantCulture) : 0;
        var toughnessChange = boost.Success ? int.Parse(boost.Groups["toughness"].Value, CultureInfo.InvariantCulture) : 0;
        return (
            () => permanent.Ref != refBefore ? "gone" : Describe(Colors(), permanent.GetEffectivePower(),
                permanent.GetEffectiveToughness(), HasKeyword(), checksTapped && permanent.IsTapped),
            times => permanent.Ref != refBefore ? "gone" : Describe(times > 0 ? changed : before, power + times * powerChange,
                toughness + times * toughnessChange, alreadyHasKeyword || keyword.Success && times > 0,
                times > 0 && checksTapped ? !untaps : alreadyTapped));
    }
}
