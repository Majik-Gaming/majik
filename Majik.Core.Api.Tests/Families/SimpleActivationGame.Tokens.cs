using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a creature token instruction prints, including the name of a named legendary token.</summary>
internal sealed partial record TokenWords(string? Name, int Count, int Power, int Toughness, IReadOnlyList<ManaColor> Colors,
    IReadOnlyList<CardSubtype> Subtypes, CardType? Extra, IReadOnlyList<string> Keywords)
{
    [GeneratedRegex(@"^Create (?:(?<name>[A-Z][^.!?]*?), a legendary|(?<count>a|an|two|three|four|five|six|seven|eight|nine|ten)) (?<p>[0-9]+)/(?<t>[0-9]+) (?<colors>colorless|[a-z, ]+?) (?<subtypes>[A-Z][A-Za-z' -]*?) (?:(?<extra>artifact|enchantment) )?creature tokens?(?: with (?<keywords>[a-z, ]+))?$")]
    private static partial Regex Printed();

    private static readonly string[] Numbers = ["a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    private static string[] Listed(string words) => words.Split([", and ", ", ", " and "], StringSplitOptions.None);

    internal static TokenWords? Of(string instruction)
    {
        if (Printed().Match(instruction) is not { Success: true } m) return null;
        var name = m.Groups["name"] is { Success: true } named ? named.Value : null;
        var count = m.Groups["count"].Value;
        var colors = m.Groups["colors"].Value;
        return new TokenWords(name, name is not null || count == "an" ? 1 : Array.IndexOf(Numbers, count) + 1,
            int.Parse(m.Groups["p"].Value, System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(m.Groups["t"].Value, System.Globalization.CultureInfo.InvariantCulture),
            colors == "colorless" ? [] : [.. Listed(colors).Select(c => Enum.Parse<ManaColor>(c, ignoreCase: true))],
            [.. m.Groups["subtypes"].Value.Replace("Time Lord", "TimeLord", StringComparison.Ordinal).Split(' ')
                .Select(s => Enum.Parse<CardSubtype>(s.Replace("-", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal)))],
            m.Groups["extra"].Success ? Enum.Parse<CardType>(m.Groups["extra"].Value, ignoreCase: true) : null,
            m.Groups["keywords"].Success ? Listed(m.Groups["keywords"].Value) : []);
    }

    // The printed size is read from the printed values: a card's own static line may give the token a bonus.
    internal void Check(Permanent token, string line, bool entersTapped = false)
    {
        token.IsToken.Should().BeTrue(line);
        token.IsTapped.Should().Be(entersTapped, line);
        token.Name.Should().Be(Name ?? string.Join(' ', Subtypes.Select(SubtypeNames.Printed)) + " Token", line);
        token.Supertypes.Contains(CardSupertype.Legendary).Should().Be(Name is not null, line);
        ((Creature)token).BasePower.Should().Be(Power, line);
        ((Creature)token).BaseToughness.Should().Be(Toughness, line);
        CardColors.GetColors(token).Should().BeEquivalentTo(Colors, line);
        token.HasType(CardType.Creature).Should().BeTrue(line);
        token.HasType(CardType.Artifact).Should().Be(Extra == CardType.Artifact, line);
        token.HasType(CardType.Enchantment).Should().Be(Extra == CardType.Enchantment, line);
        // CR 702.73a: changeling adds every creature type without changing the name.
        if (Keywords.Contains("changeling")) Changeling.IsEveryCreatureType(token).Should().BeTrue(line);
        else token.PrintedSubtypes.Should().Equal(Subtypes, line);
        foreach (var subtype in Subtypes) token.HasSubtype(subtype).Should().BeTrue($"{subtype}: {line}");
        // And no other: what the token itself is created with.
        token.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>().Select(a => a.Keyword.ToLowerInvariant())
            .Should().BeEquivalentTo(Keywords, line);
        foreach (var keyword in Keywords.Where(word => word is not ("changeling" or "prowess")))
            token.HasEffectiveKeyword(keyword).Should().BeTrue($"{keyword}: {line}");
    }
}

internal sealed partial record PrintedActivation
{
    private static (TokenWords? Creatures, CountedWords? Amount, string? Predefined, int Each) ReadTokenBatch(string instruction)
    {
        if (TokenBatchWords.Read(instruction) is { Count: { } count } batch)
        {
            if (TokenWords.Of("Create three " + batch.Body) is { } creature)
                return (creature, count, null, batch.Each);
            if (PredefinedTokenWords.Read("Create three " + batch.Body) is { Tapped: false } predefined)
                return (null, count, predefined.Name, batch.Each);
        }
        const string prefix = "Create X ";
        if (!instruction.StartsWith(prefix, StringComparison.Ordinal)) return (TokenWords.Of(instruction), null, null, 1);
        const string where = ", where X is ";
        var at = instruction.IndexOf(where, StringComparison.Ordinal);
        var amount = at < 0 ? null : CountedWords.Of("draw cards equal to " + instruction[(at + where.Length)..])
            ?? throw new ArgumentException($"The game needs a count for '{instruction}'.", nameof(instruction));
        var body = instruction[prefix.Length..(at < 0 ? instruction.Length : at)];
        return body.Contains(" creature tokens", StringComparison.Ordinal)
            ? (TokenWords.Of("Create three " + body), amount, null, 1)
            : (null, amount, body[..^" tokens".Length] + " Token", 1);
    }
}

internal sealed partial class SimpleActivationGame
{
    private readonly HashSet<Permanent> _permanentsBefore = [];
    private List<CardMovedEvent> _namedTokenMoves = [];
    private int _batchSize;

    internal void ReadBatchSize() =>
        _batchSize = _printed.TokenCount is { } count
            ? count.Count(_game, _you, _source) * _printed.TokensPerMatch
            : _printed.Tokens?.Count ?? 3;

    private void RememberPermanents()
    {
        foreach (var seat in _game.Players)
            _permanentsBefore.UnionWith(seat.Zones.Battlefield.CardsView.OfType<Permanent>());
        if (_printed.Tokens?.Name is not null) _namedTokenMoves = _game.Record<CardMovedEvent>();
    }

    // CR 111.2, 111.3: the tokens are under the player who activated the ability, and under no one else.
    private void CheckTokens(int times = 1)
    {
        if (_printed.PredefinedBatch is { } predefined)
        {
            var created = _you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(token => token.IsToken && !_permanentsBefore.Contains(token)).ToArray();
            created.Should().HaveCount(_batchSize * times, _line);
            created.Should().OnlyContain(token => token.Name == predefined && token.Owner == _you);
            return;
        }
        if (_printed.Tokens is not { } words) return;
        if (words.Name is not null)
        {
            // CR 704.5j: doubling creates both tokens before the legend rule leaves one in play.
            var arrivals = _namedTokenMoves.Where(move => move.ToZone == ZoneType.Battlefield
                && move.Card is Permanent { IsToken: true } token && !_permanentsBefore.Contains(token)).ToArray();
            arrivals.Should().HaveCount(words.Count * times, _line);
            arrivals.Should().OnlyContain(move => move.LkiController == _you, _line);
        }

        foreach (var seat in _game.Players)
        {
            var made = seat.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(p => p.IsToken && !_permanentsBefore.Contains(p)).ToArray();
            var survivors = words.Name is null ? _batchSize * times : 1;
            made.Should().HaveCount(ReferenceEquals(seat, _you) ? survivors : 0, $"{seat.Name}: {_line}");
            foreach (var token in made)
            {
                token.Owner.Should().BeSameAs(_you, _line);
                token.Controller.Should().BeSameAs(_you, _line);
                words.Check(token, _line);
            }
        }
    }
}
