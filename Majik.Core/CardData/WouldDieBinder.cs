using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData;

/// <summary>Materializes the printed static death replacement once per bearer (CR 614.1a, 700.4).</summary>
internal static class WouldDieBinder
{
    private static readonly Regex Line = new(
        @"\AIf (?<subject>.+) would die, (?:instead exile that card and create|exile it instead and you create) "
        + @"a (?<power>[0-9]+)/(?<toughness>[0-9]+) (?<color>white|blue|black|red|green) "
        + @"(?<subtype>[A-Za-z]+) creature token\.\z", RegexOptions.CultureInvariant);

    private static readonly Regex TypedSubject = new(
        @"\A(?:a |an |another )(?<nontoken>nontoken )?(?<type>creature|planeswalker|artifact|enchantment|land|battle|permanent)"
        + @"(?<player> you control| an opponent controls| you own| an opponent owns)?\z", RegexOptions.CultureInvariant);

    internal static void Bind(ICard card, CardEntity? print, ReplacementBus? replacements, ZoneService? zones)
    {
        if (replacements is null || card is not Permanent permanent || print?.OracleText is not { } oracle
            || !oracle.Contains(" would die,", StringComparison.Ordinal)) return;
        if (print.PrintedWouldDieClause is not { } clause) return;

        WouldDieReplacement.Bind(permanent, clause, replacements, zones);
    }

    internal static WouldDieClause? Parse(string name, string oracle)
    {
        foreach (var paragraph in oracle.Split('\n'))
        {
            var line = Line.Match(paragraph.Trim());
            if (!line.Success || ParseSubject(line.Groups["subject"].Value, name) is not { } subject
                || !int.TryParse(line.Groups["power"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int power)
                || !int.TryParse(line.Groups["toughness"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int toughness)
                || !Enum.TryParse<ManaColor>(line.Groups["color"].Value, ignoreCase: true, out var color)
                || !Enum.TryParse<CardSubtype>(line.Groups["subtype"].Value, out var subtype)) continue;

            var token = new TokenFactory.TokenSpec(subtype.ToString(), power, toughness,
                ImmutableArray.Create(subtype), Colors: ImmutableArray.Create(color));
            var rider = new DeathTokenRider(token, $"a {power}/{toughness} {line.Groups["color"].Value} {token.Name} token");
            return new WouldDieClause(subject, ZoneType.Battlefield, ZoneType.Exile, rider);
        }
        return null;
    }

    private static DeathSubject? ParseSubject(string text, string name)
    {
        if (text == name || text == "this creature" || text == "this permanent")
            return new DeathSubject(DeathObject.Self, null, false, DeathPlayer.Any);

        var match = TypedSubject.Match(text);
        if (!match.Success) return null;
        var which = text.StartsWith("another ", StringComparison.Ordinal) ? DeathObject.Other : DeathObject.Any;
        var player = match.Groups["player"].Value switch
        {
            " you control" => DeathPlayer.YourControl,
            " an opponent controls" => DeathPlayer.OpponentControl,
            " you own" => DeathPlayer.YourOwnership,
            " an opponent owns" => DeathPlayer.OpponentOwnership,
            _ => DeathPlayer.Any,
        };
        CardType? type = Enum.TryParse<CardType>(match.Groups["type"].Value, ignoreCase: true, out var parsed) ? parsed : null;
        return new DeathSubject(which, type, match.Groups["nontoken"].Success, player);
    }
}
