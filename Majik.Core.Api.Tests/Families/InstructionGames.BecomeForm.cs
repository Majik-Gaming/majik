using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record InstructionGame
{
    [GeneratedRegex(@"base power and toughness (?<p>-?[0-9]+)/(?<t>-?[0-9]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrintedForm();

    [GeneratedRegex(@"\btarget (?<noun>.+?) (?:has|loses|becomes) ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrintedFormTarget();

    internal string? FormTarget => SetsBaseSize(Words)
        && PrintedFormTarget().Match(Words).Groups["noun"] is { Success: true } noun
            ? noun.Value.Replace(" other than this creature", "", StringComparison.Ordinal) : null;

    private static bool SetsBaseSize(string words) => PrintedForm().IsMatch(words);

    internal static (int Power, int Toughness)? ReadBaseSize(string words) =>
        PrintedForm().Match(words) is { Success: true } form ? (Number(form, "p"), Number(form, "t")) : null;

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

    [GeneratedRegex(@" and gains (?<keywords>[a-z, ]+?)(?: until end of turn)?\.?\z", RegexOptions.CultureInvariant)]
    private static partial Regex GainedKeywords();

    internal static Action<int> WatchBaseSize(Permanent creature, string words)
    {
        var expected = ReadBaseSize(words) ?? throw new NotSupportedException(words);
        var kept = (creature.GetEffectivePower(), creature.GetEffectiveToughness());
        var (_, types) = ReadFormShape(words);
        // CR 613.1f: what the words give, apart from what the creature had before.
        var gained = GainedKeywords().Match(words) is { Success: true } gains
            ? gains.Groups["keywords"].Value.Split([", and ", ", ", " and "], StringSplitOptions.RemoveEmptyEntries) : [];
        var had = gained.Where(creature.HasEffectiveKeyword).ToArray();
        var keptTypes = CurrentCharacteristics.Subtypes(creature).Select(type => type.ToString()).Order().ToArray();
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
        };
    }

    private static int Number(Match match, string group) =>
        int.Parse(match.Groups[group].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);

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
