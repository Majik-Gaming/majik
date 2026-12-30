using System.Text.RegularExpressions;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Add ...": each resolving spell's controller gets the printed mana, in the step it resolves in (CR 106.4,
/// 608.2c). A colour that is asked for is left to the scripted first candidate.</summary>
internal sealed partial class AddManaSpellGame : BoardSpellGame
{
    private const string Colors = "WUBRGC";

    internal override string Row => "add-mana";
    internal override string Words => "add {B}{B}{B}";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
    [
        "add {B} for each creature you control",
        "add two mana in any combination of colors",
        "add {C}{C}. This mana can't be spent to cast spells",
    ];

    [GeneratedRegex(@"\{([WUBRGC])\}")]
    private static partial Regex Symbol();

    /// <summary>The mana <paramref name="words"/> print, one letter for each.</summary>
    internal static string Printed(string words)
    {
        var symbols = Symbol().Matches(words).Select(match => match.Groups[1].Value).ToList();
        if (symbols.Count == 0) return "W";
        return words.Contains("} or {", StringComparison.Ordinal) ? symbols[0] : string.Concat(symbols);
    }

    internal static string Letters(IEnumerable<ManaColor> colors) =>
        string.Concat(colors.Select(color => color switch
        {
            ManaColor.White => 'W',
            ManaColor.Blue => 'U',
            ManaColor.Black => 'B',
            ManaColor.Red => 'R',
            ManaColor.Green => 'G',
            _ => 'C',
        }).Order());

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        Held(game, casters, Printed(words));

    /// <summary>Each seat holds <paramref name="one"/> for each spell it controlled, and nothing else.</summary>
    internal static Board Held(TestGame game, IReadOnlyList<Player> casters, string one) =>
        new(
            () => string.Join(",", game.Players.Select(player =>
            {
                var held = player.ManaPool.Units;
                Xunit.Assert.All(held, unit => Xunit.Assert.Equal(ManaDuration.Step, unit.Lasts));
                return Letters(held.Select(unit => unit.Color));
            })),
            string.Join(",", game.Players.Select(player => string.Concat(
                string.Concat(Enumerable.Repeat(one, casters.Count(caster => caster == player))).Order()))));
}
