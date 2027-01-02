using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record InstructionGame
{
    [GeneratedRegex(@"base (?:power and toughness (?:become )?(?<p>-?[0-9]+|X)/(?<t>-?[0-9]+|X)|power (?<p>-?[0-9]+)|toughness (?<t>-?[0-9]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrintedForm();

    [GeneratedRegex(@"\btarget (?<noun>.+?) (?:has|loses|gains|becomes) ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrintedFormTarget();

    [GeneratedRegex(@"base power and toughness of target (?<noun>.+?) become ", RegexOptions.CultureInvariant)]
    private static partial Regex SizedTarget();

    [GeneratedRegex(@"base power becomes equal to target (?<noun>.+?)'s power\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReadsTargetPower();

    internal bool ChoosesBaseValue => Words.Contains(" or base toughness ", StringComparison.Ordinal);

    internal bool CountsTowns => Words.EndsWith("base power becomes equal to the number of Towns you control",
        StringComparison.Ordinal);

    internal static readonly string[] TownsInSizeGame = ["Adventurer's Inn", "Capital City", "Adventurer's Inn"];

    internal string? FormTarget => (PrintedForm().IsMatch(Words) ? PrintedFormTarget()
        : ReadsTargetPower().IsMatch(Words) ? ReadsTargetPower() : SizedTarget()).Match(Words)
        .Groups["noun"] is { Success: true } noun
            ? noun.Value.Replace(" other than this creature", "", StringComparison.Ordinal) : null;

    private static bool SetsBaseSize(string words) => PrintedForm().IsMatch(words) || ReadsTargetPower().IsMatch(words)
        || new InstructionGame(words).CountsTowns;

    internal bool GivesYourCreaturesEveryType => Words ==
        "Until end of turn, creatures you control have base power and toughness X/X and gain all creature types";

    internal static (int Power, int Toughness)? ReadBaseSize(string words,
        (int Power, int Toughness)? kept = null, int announcedX = 0)
    {
        var match = PrintedForm().Match(words);
        if (!match.Success || kept is null && (!match.Groups["p"].Success || !match.Groups["t"].Success)) return null;
        return (match.Groups["p"].Success ? Number(match, "p", announcedX) : kept.GetValueOrDefault().Power,
            match.Groups["t"].Success && !new InstructionGame(words).ChoosesBaseValue
                ? Number(match, "t", announcedX) : kept.GetValueOrDefault().Toughness);
    }

    [GeneratedRegex(@"\bbecomes an? (?<form>.*?) with base power and toughness ", RegexOptions.CultureInvariant)]
    private static partial Regex PrintedFormShape();

    internal static (string[] Colors, string[] Subtypes) ReadFormShape(string words)
    {
        var name = PrintedFormShape().Match(words).Groups["form"].Value;
        var colors = new List<string>();
        var types = new List<string>();
        foreach (var word in CreatureTypes.Subtypes(name))
        {
            if (word is "white" or "blue" or "black" or "red" or "green") colors.Add(word);
            else if (CreatureTypes.ToSubtype(word) is { } type && CreatureTypes.IsCreatureType(type))
                types.Add(type.ToString());
        }

        return ([.. colors.Order()], [.. types.Order()]);
    }

    [GeneratedRegex(@" gains (?<keywords>[a-z, ]+?)(?: and has base | until end of turn|\.?\z)", RegexOptions.CultureInvariant)]
    private static partial Regex GainedKeywords();

    [GeneratedRegex(@" with base power and toughness -?[0-9]+/-?[0-9]+ and (?<keywords>[a-z, ]+) until end of turn\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex FormKeywords();

    internal static Action<int> WatchBaseSize(Permanent creature, string words, int announcedX = 0)
    {
        var kept = (creature.GetEffectivePower(), creature.GetEffectiveToughness());
        var expected = ReadBaseSize(words, kept, announcedX) ?? kept;
        if (new InstructionGame(words).CountsTowns) expected.Item1 = TownsInSizeGame.Length;
        var (colors, types) = ReadFormShape(words);
        var everyType = words.EndsWith(" and gain all creature types", StringComparison.Ordinal);
        if (everyType) types = CreatureTypes.AllSubtypes.Select(type => type.ToString()).Order().ToArray();
        // CR 613.1f: what the words give, apart from what the creature had before.
        var gains = GainedKeywords().Match(words);
        if (!gains.Success) gains = FormKeywords().Match(words);
        var gained = gains.Groups["keywords"].Value.Split([", and ", ", ", " and "], StringSplitOptions.RemoveEmptyEntries);
        var had = gained.Where(creature.HasEffectiveKeyword).ToArray();
        var keptTypes = CurrentCharacteristics.Subtypes(creature).Select(type => type.ToString()).Order().ToArray();
        var keptColors = CurrentCharacteristics.Colors(creature).Select(color => color.ToString().ToLowerInvariant()).Order().ToArray();
        var identity = creature.Ref;
        return times =>
        {
            if (!creature.IsPresentOnBattlefield || creature.Ref != identity) return;
            Assert.Equal(times > 0 ? expected : kept,
                (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
            Assert.Equal(times > 0 ? gained : had, gained.Where(creature.HasEffectiveKeyword));
            if (types.Length != 0)
            {
                Assert.Equal(times > 0 ? types : keptTypes,
                    CurrentCharacteristics.Subtypes(creature).Select(type => type.ToString()).Order());
            }
            if (colors.Length != 0)
                Assert.Equal(times > 0 ? colors : keptColors,
                    CurrentCharacteristics.Colors(creature).Select(color => color.ToString().ToLowerInvariant()).Order());
        };
    }

    private static int Number(Match match, string group, int announcedX = 0) =>
        match.Groups[group].ValueSpan.SequenceEqual("X") ? announcedX
            : int.Parse(match.Groups[group].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);

    internal bool BecomesEnchantment => IsBecomingEnchantment(Words);

    private static bool IsBecomingEnchantment(string words) =>
        string.Equals(words.TrimEnd('.'), "this permanent becomes an enchantment", StringComparison.OrdinalIgnoreCase);

    // The ability is about a permanent that is a creature, so a source that is still asleep is woken first.
    internal static void Wake(TestGame game, Permanent source)
    {
        if (CurrentCharacteristics.HasType(source, CardType.Creature)) return;
        game.Services.Effects.Register(TypeEffects.Becomes(source, CardType.Creature, [CardSubtype.Soldier], false));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 2, 4, false));
    }

    // CR 205.1a: the enchantment card type replaces the others, and the creature types go with them.
    private static Action<int> WatchBecomeEnchantment(Permanent source)
    {
        var identity = source.Ref;
        var kept = CurrentCharacteristics.Types(source).Order().ToArray();
        Assert.Contains(CardType.Creature, kept);
        return times =>
        {
            if (!source.IsPresentOnBattlefield || source.Ref != identity) return;
            Assert.Equal(times > 0 ? [CardType.Enchantment] : kept, CurrentCharacteristics.Types(source).Order().ToArray());
            if (times > 0)
                Assert.DoesNotContain(CurrentCharacteristics.Subtypes(source), CreatureTypes.IsCreatureType);
        };
    }
}
