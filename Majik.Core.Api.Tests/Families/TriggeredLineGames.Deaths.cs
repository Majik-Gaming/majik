using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of "Whenever [creature] dies": every creature of a mixed board dies one after another, and the printed
/// words say which of them the ability triggers on and what it then does (CR 603.10a, 700.4). The words are asked of each
/// creature as it stands before it dies.</summary>
internal static partial class TriggeredLineGames
{
    [GeneratedRegex(@"^Whenever (?<subject>.+) dies$")]
    private static partial Regex DeathWords();

    [GeneratedRegex(@"\bwith toughness (?<n>\d+) or (?<way>greater|less)\b")]
    private static partial Regex Toughened();

    /// <summary>Whether the printed words name this creature's death, asked while it is on the battlefield.</summary>
    internal static bool DiesNamed(string trigger, Permanent victim, Permanent source, Player you)
    {
        var subject = DeathWords().Match(trigger).Groups["subject"].Value;
        if (subject.StartsWith("~ or ", StringComparison.Ordinal))
        {
            if (ReferenceEquals(victim, source)) return true;
            subject = subject["~ or ".Length..];
        }

        var ok = true;
        bool Take(string words)
        {
            var found = Regex.IsMatch(subject, words);
            if (found) subject = Regex.Replace(subject, words, "").Replace("  ", " ").Trim();
            return found;
        }

        if (Take(@"\ban opponent controls\b")) ok &= !ReferenceEquals(victim.Controller, you);
        if (Take(@"\bnontoken\b")) ok &= !victim.IsToken;
        if (Take(@"\btoken\b")) ok &= victim.IsToken;
        if (Take(@"\bcreature or planeswalker\b")) ok &= victim.HasType(CardType.Creature) || victim.HasType(CardType.Planeswalker);
        if (Take(@"\bcreature or artifact\b")) ok &= victim.HasType(CardType.Creature) || victim.HasType(CardType.Artifact);
        if (Toughened().Match(subject) is { Success: true } bound)
        {
            var n = int.Parse(bound.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            ok &= victim.HasType(CardType.Creature) && (bound.Groups["way"].Value == "greater"
                ? victim.GetEffectiveToughness() >= n : victim.GetEffectiveToughness() <= n);
            Take(@"\bwith toughness \d+ or (greater|less)\b");
        }

        subject = Regex.Replace(subject, "^an? ", "");
        return ok && Picks(subject, victim, source, you, []);
    }

    /// <summary>The creatures that die: the mixed board of each player, a token of each, and one for each word the line
    /// names that the board lacks.</summary>
    private static List<Permanent> Victims(TestGame game, TriggeredWords words, Player you)
    {
        var victims = new List<Permanent>();
        foreach (var player in game.Players)
        {
            var theirs = Board.Fill(game, player);
            victims.AddRange(theirs);
            using (game.Game.EnterScope())
                victims.AddRange(TokenFactory.CreateCopies(theirs[3], player, 1, game.Services.Zones));
            var subject = DeathWords().Match(words.Trigger).Groups["subject"].Value;
            foreach (Match word in Regex.Matches(subject, @"\b[A-Z]\w+\b"))
                if (Enum.TryParse<CardSubtype>(word.Value, out var subtype))
                    victims.Add(Fixture(game, player, subtype));
            if (subject.Contains("artifact", StringComparison.Ordinal))
                victims.Add((Permanent)game.Place(player, "Sol Ring"));
            if (subject.Contains("planeswalker", StringComparison.Ordinal))
            {
                var walker = (Permanent)game.Place(player, "Chandra Nalaar");
                using var scope = game.Game.EnterScope();
                walker.Counters.Add(CounterType.Loyalty, 6);
                victims.Add(walker);
            }
        }

        return victims;
    }

    private static Permanent Fixture(TestGame game, Player player, CardSubtype subtype)
    {
        var definition = CardDefinition.Creature("Fixture " + subtype, "", 2, 2).WithSubtypes(subtype);
        var card = (Permanent)game.Place(player, (Card)DefinitionBuild.Build(definition.Build(), player));
        card.ClearSummoningSickness();
        return card;
    }

    /// <summary>A creature on a mixed board whose death the words name; the source stays.</summary>
    internal static Permanent ANamedVictim(TestGame game, TriggeredWords words, Player you, Permanent source)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < 10; i++) game.Place(player, Land, ZoneType.Library);
        return Victims(game, words, you).First(victim => DiesNamed(words.Trigger, victim, source, you));
    }

    /// <summary>Each victim dies in turn and then the source; the ability resolves after each death the words name, and no
    /// other death changes anything.</summary>
    public static async Task PlayDeaths(TestGame game, Player you, TriggeredWords words, Permanent source)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < 60; i++) game.Place(player, Land, ZoneType.Library);
        var victims = Victims(game, words, you);
        victims.Add(source);
        var fired = 0;
        foreach (var victim in victims)
        {
            if (victim.Zone != ZoneType.Battlefield) continue;
            var expected = DiesNamed(words.Trigger, victim, source, you);
            var board = new Board([], []);
            if (words.Optional && expected) game.Script(you).QueueYesNo(true);
            DiesDrawProof.Kill(game, victim);
            var pending = game.Services.Triggers.PendingCount;
            pending.Should().Be(expected ? 1 : 0, $"'{words.Trigger}' and {victim.Name} under {victim.Owner?.Name}");
            var before = Look(game, words, source, you, null, [], board);
            await game.ResolveAsync();
            var after = Capture(game, words);
            if (expected)
            {
                fired++;
                Compare(game, you, words, before, after);
            }
            else
                Compare(game, you, words with { Draws = 0, Gains = 0, Counters = 0, Power = 0, Toughness = 0, Keywords = [] },
                    before with { Named = [] }, after);
        }

        fired.Should().BeGreaterThan(0, $"some death on this board is '{words.Trigger}'");
    }
}
