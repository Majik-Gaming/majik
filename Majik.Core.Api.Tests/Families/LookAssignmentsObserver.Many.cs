using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class LookAssignmentsObserver
{
    [GeneratedRegex(@"\. (?:Put|You may reveal|You may put) (?<how>all |any number of |up to \w+ )?(?<noun>.+?) (?:revealed this way|from among them)(?= (?:and put|into your hand))")]
    private static partial Regex TypedPicks();

    // The shared whole-card games call Check with an eligible printed-kind witness.
    internal static bool ProvesLibraryReveal(string card) => Proves(card, static _ => true);

    internal static bool ProvesChosenOrder(string card) =>
        Proves(card, static words => words.Contains("in any order", StringComparison.Ordinal));

    private static bool Proves(string card, Func<string, bool> accepts) => CardImplementation.RefusalOf(card) is null
        && WholeCards.WholeCards.LinesOf(card).Any(line => accepts(line.Text) && Reads(line.Text)
            && (PrintedTake.Of(line.Text) is not null || TopBattlefieldObserver.Reads(line.Text))
            && line.Family is InstructionSpellFamily or SimpleActivationFamily or TriggeredLineFamily
            && WholeCards.WholeCards.LineGames.TryGetValue(line.Family.Name, out var game) && game.CanPlay(card));

    internal static string? LibraryWitness(string words) =>
        TopBattlefieldObserver.Witness(words) ?? (Look().IsMatch(words) && PrintedTake.Of(words) is { } take
            ? PrintedTake.Witness(take.Kinds[0]) : null);

    private sealed record PrintedTake(string[] Kinds, bool All, bool Any, bool Slots, int? Cap, bool Optional,
        int? Power, int? Mana, string? Prechoice)
    {
        internal static PrintedTake? Of(string words)
        {
            if (words.StartsWith("choose creature or land.", StringComparison.OrdinalIgnoreCase))
                return new(["land"], true, false, false, null, false, null, null, "land");
            var followed = TypedPicks().Match(words);
            if (!followed.Success) return null;
            var noun = followed.Groups["noun"].Value;
            if (noun is "card" or "cards" || Picks().IsMatch(followed.Value + " into your hand")) return null;
            var how = followed.Groups["how"].Value;
            var bounded = noun.IndexOf(" with ", StringComparison.Ordinal);
            if (how.Length == 0 && bounded < 0 && !noun.StartsWith("a non", StringComparison.Ordinal)
                && !noun.Contains(" card", StringComparison.Ordinal)
                && !words.Contains("Reveal the top ", StringComparison.OrdinalIgnoreCase)) return null;
            var bound = bounded < 0 ? "" : noun[(bounded + 6)..];
            if (bounded >= 0) noun = noun[..bounded];
            var distinctSlots = noun.Contains(" card and/or ", StringComparison.Ordinal)
                || noun.Contains(", and/or ", StringComparison.Ordinal);
            var kinds = noun.Replace(" cards", "", StringComparison.Ordinal).Replace(" card", "", StringComparison.Ordinal)
                .Split([", and/or ", " and/or ", " and ", ", or ", " or "], StringSplitOptions.None)
                .SelectMany(part => part.Contains(", non", StringComparison.Ordinal) ? [part] : part.Split(", "))
                .Select(part => part.StartsWith("an ", StringComparison.Ordinal) ? part[3..]
                    : part.StartsWith("a ", StringComparison.Ordinal) ? part[2..] : part)
                .ToArray();
            var maximum = bound.Length == 0 ? (int?)null : int.Parse(bound.Split(' ')[^3], CultureInfo.InvariantCulture);
            var cap = how.StartsWith("up to ", StringComparison.Ordinal) ? Number(how[6..].Trim(), 0) : (int?)null;
            return new(kinds, how == "all ", how == "any number of ", distinctSlots, cap,
                words.Contains(". You may ", StringComparison.Ordinal) || how == "any number of " || cap is not null,
                bound.StartsWith("power ", StringComparison.Ordinal) ? maximum : null,
                bound.StartsWith("mana value ", StringComparison.Ordinal) ? maximum : null, null);
        }

        internal bool Qualifies(ICard card) => Kinds.Any(kind => IsKind(card, kind))
            && (Power is null || card is Permanent permanent && permanent.CardPowerAndToughness() is { Power: var p } && p <= Power)
            && (Mana is null || SpellManaValue.Of(card) <= Mana);

        internal ICard[] Select(ICard[] eligible, int max)
        {
            if (All) return eligible;
            if (!Slots) return eligible.TakeLast(max).ToArray();
            // These stock cards have one of the printed roles each. The mixed-role game has its own board.
            var picks = new List<ICard>();
            foreach (var kind in Kinds)
                if (eligible.LastOrDefault(card => IsKind(card, kind) && !picks.Contains(card)) is { } card)
                    picks.Add(card);
            return picks.ToArray();
        }

        internal ICard[] Stock(TestGame game, Player player, string words)
        {
            var matches = Kinds.Select(kind => Witness(kind)
                ?? throw new ArgumentException($"No library witness for '{kind}'.")).ToArray();
            var nearMiss = Power == 3 ? "Rumbling Baloth" : Power is not null || Mana is not null ? "Hill Giant" : "Forest";
            if (Prechoice is not null) nearMiss = "Grizzly Bears";
            else if (Kinds.Contains("land") || Kinds.Contains("Island")) nearMiss = "Shock";
            var extras = Slots ? Array.Empty<string>() : Enumerable.Repeat(matches[0], 4);
            var random = words.Contains("in a random order", StringComparison.Ordinal);
            var ordered = words.Contains("in any order", StringComparison.Ordinal);
            IEnumerable<string> prefix;
            if (random && Slots)
                prefix = matches.Take(2).Concat([nearMiss, nearMiss]).Concat(matches.Skip(2));
            else if ((random || ordered) && !Slots)
                prefix = All && Look().Match(words).Groups["count"].Value == "two"
                    ? new[] { nearMiss, nearMiss }.Concat(matches)
                    : new[] { matches[0], nearMiss, nearMiss }.Concat(matches.Skip(1));
            else
                prefix = Slots || matches.Length > 1 ? matches.Append(nearMiss) : [matches[0], nearMiss];
            return prefix.Concat(extras).Concat(["Mountain", "Shock", matches[0]])
                .Select(name => game.Place(player, name, ZoneType.Library)).ToArray();
        }

        private static bool IsKind(ICard card, string kind) => kind switch
        {
            "noncreature, nonland" => !card.HasType(CardType.Creature) && !card.HasType(CardType.Land),
            "snow permanent" => card.Supertypes.Contains(CardSupertype.Snow)
                && card.CardTypes.Any(type => type is not (CardType.Instant or CardType.Sorcery or CardType.Kindred)),
            _ => Enum.TryParse<CardType>(kind, ignoreCase: true, out var type) ? card.CardTypes.Contains(type)
                : card.Subtypes.Any(subtype => subtype.ToString() == kind),
        };

        internal static string? Witness(string kind) => kind switch
        {
            "Cleric" => "Soul Warden", "Rogue" => "Merfolk Looter", "Warrior" => "Goblin Piker", "Wizard" => "Prodigal Sorcerer",
            "Angel" => "Serra Angel", "Demon" => "Lord of the Pit", "Zombie" => "Scathe Zombies", "Kavu" => "Kavu Climber",
            "snow permanent" => "Snow-Covered Island", "noncreature, nonland" => "Opt",
            "Assassin" => "Royal Assassin", "Rat" => "Relentless Rats", "Goblin" => "Tarfire", "Island" => "Hallowed Fountain",
            _ => TopTakeObserver.Witness(kind),
        };
    }
}
