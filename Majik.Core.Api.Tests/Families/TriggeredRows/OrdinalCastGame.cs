using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.2: cast fewer than, exactly, and more than the ordinal, with nonmatching casts in between.</summary>
internal static partial class OrdinalCastGame
{
    [GeneratedRegex(@"( casts? (?:your|their) )(first|second|third|fourth)(?=(?: instant or sorcery| noncreature)? spell each turn\^)")]
    private static partial Regex PrintedOrdinal();

    internal static string ChangeOrdinal(string line) =>
        PrintedOrdinal().Replace(line, match => match.Groups[1].Value + (match.Groups[2].Value == "first" ? "second" : "first"));

    internal static IReadOnlyList<string> Heads { get; } =
    [
        "Whenever you cast your first instant or sorcery spell each turn",
        "Whenever an opponent casts their second spell each turn",
        "Whenever a player casts their third spell each turn",
        "Whenever you cast your fourth noncreature spell each turn",
    ];

    // The haste game casts its subject, then another creature. Read the subject's separate damage in that scene.
    [GeneratedRegex(@"^(?:[^—]+ — )?Whenever you cast your second spell each turn, [^,.]+ deals (?<amount>\d+) damage to each opponent\.$")]
    private static partial Regex SecondCastDamage();

    internal static int DamageToEachOpponentOnTheSecondCast(CardEntity? card) => card is null ? 0
        : PrintedLines.Of(card).Select(line => SecondCastDamage().Match(line.Text)).Where(match => match.Success)
            .Sum(match => int.Parse(match.Groups["amount"].Value, System.Globalization.CultureInfo.InvariantCulture));

    internal static bool IsOrdinal(string head) => head.EndsWith(" spell each turn", StringComparison.Ordinal);

    internal static (int Nth, CastSpells.Spell Match, CastSpells.Spell? Miss) Fixtures(string head)
    {
        var possessive = head.StartsWith("Whenever you cast ", StringComparison.Ordinal) ? " your " : " their ";
        var subject = head[(head.IndexOf(possessive, StringComparison.Ordinal) + possessive.Length)..];
        var space = subject.IndexOf(' ');
        var nth = subject[..space] switch
        {
            "first" => 1,
            "second" => 2,
            "third" => 3,
            "fourth" => 4,
            _ => throw new InvalidOperationException("No cast ordinal in " + head),
        };
        var kind = subject[space..] switch
        {
            " spell each turn" => "a",
            " noncreature spell each turn" => "a noncreature",
            " instant or sorcery spell each turn" => "an instant or sorcery",
            _ => throw new InvalidOperationException("No cast fixtures for " + head),
        };
        return (nth, CastSpells.Kinds[kind].Match, CastSpells.Kinds[kind].Miss);
    }

    internal static async Task LeadUp(TestGame game, Player caster, int nth, CastSpells.Spell match, CastSpells.Spell? miss)
    {
        // A miss at the point where the next matching cast will qualify can never fire the ability.
        for (var i = 1; i < nth; i++) await Cast(game, caster, match);
        if (miss is not null) await Cast(game, caster, miss);
    }

    internal static async Task Cause(TestGame game, Player caster, Player other, Permanent source, string head, Func<Action<int>> watch)
    {
        var (nth, match, miss) = Fixtures(head);
        if (!head.StartsWith("Whenever a player ", StringComparison.Ordinal))
            for (var i = 0; i < nth; i++) await Cast(game, other, match);

        await LeadUp(game, caster, nth, match, miss);
        Assert.DoesNotContain(game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>(), firing => firing.Source == source);
        await Cast(game, caster, match);
        await Cast(game, caster, match);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    private static Task Cast(TestGame game, Player caster, CastSpells.Spell spell) =>
        CastSpells.Cast(game, caster, CastSpells.Hold(game, caster, spell));
}
