using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The group of "all [other] [colour] [nouns]", read here from the words: card type nouns and at most one colour.
/// </summary>
internal sealed record PrintedGroup(bool Exiles, bool Other, bool Black, IReadOnlyList<string> Nouns)
{
    private static readonly string[] Types = ["artifacts", "creatures", "enchantments", "lands"];

    internal static PrintedGroup Of(string verb, string words)
    {
        words = words["all ".Length..];
        var other = words.StartsWith("other ", StringComparison.Ordinal);
        if (other) words = words["other ".Length..];
        var black = words.StartsWith("black ", StringComparison.Ordinal);
        if (black) words = words["black ".Length..];
        var nouns = words.Split([", and ", " and ", ", "], StringSplitOptions.None);
        if (nouns.Except(Types).Any()) throw new ArgumentException($"'{words}' is no group these games know.", nameof(words));
        return new PrintedGroup(verb == "Exile", other, black, nouns);
    }
}

/// <summary>
/// What one printed line "[costs]: Draw a card.", "You gain 1 life.", "Scry 1.", "Surveil 1.", "Mill a card.", "Each
/// player mills a card.", "Destroy all [group]." or "Exile all [group]." asks, read here from its words and never
/// from the engine's reading of it. A new cost adds its arrangement to <see cref="SimpleActivationGame"/>; a new
/// instruction adds its words and what it changes.
/// </summary>
internal sealed partial record PrintedActivation(
    string Mana, bool TapsSource, bool SacrificesSource, string? Noun, bool Another, int Draws, int Life, bool SorcerySpeed, bool OnceEachTurn,
    int Scry, int Surveil, int Mill, bool EachPlayerMills)
{
    [GeneratedRegex(@"^(?<verb>Destroy|Exile) (?<group>all .+)$")]
    private static partial Regex Removing();

    /// <summary>The group the line destroys or exiles.</summary>
    internal PrintedGroup? Removal { get; init; }

    [GeneratedRegex(@"^Scry (?<n>[0-9]+)$")]
    private static partial Regex Scrying();

    [GeneratedRegex(@"^Surveil (?<n>[0-9]+)$")]
    private static partial Regex Surveilling();

    [GeneratedRegex(@"^(?<who>Mill|Each player mills) (?<n>a|two|three|four|five) cards?$")]
    private static partial Regex Milling();

    [GeneratedRegex(@"^Draw (?<n>a|two|three|four|five) cards?$")]
    private static partial Regex Draw();

    [GeneratedRegex(@"^You gain (?<n>[0-9]+) life$")]
    private static partial Regex Gain();

    [GeneratedRegex(@"^Sacrifice (?<article>a|an|another) (?<noun>.+)$")]
    private static partial Regex SacrificeOther();

    internal static PrintedActivation Of(string line)
    {
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        var (costs, effect) = (line[..colon].Split(", "), line[(colon + 2)..]);
        var instruction = effect[..effect.IndexOf('.')];
        static int Word(string n) => n switch { "a" => 1, "two" => 2, "three" => 3, "four" => 4, _ => 5 };
        static int Digits(Regex shape, string words) => shape.Match(words) is { Success: true } match
            ? int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) : 0;
        var draws = Draw().Match(instruction) is { Success: true } draw ? Word(draw.Groups["n"].Value) : 0;
        var (life, scry, surveil) = (Digits(Gain(), instruction), Digits(Scrying(), instruction), Digits(Surveilling(), instruction));
        var milling = Milling().Match(instruction);
        var mill = milling.Success ? Word(milling.Groups["n"].Value) : 0;
        var removing = Removing().Match(instruction);
        var removal = removing.Success ? PrintedGroup.Of(removing.Groups["verb"].Value, removing.Groups["group"].Value) : null;
        if (draws + life + scry + surveil + mill == 0 && removal is null)
            throw new ArgumentException($"'{instruction}' is no instruction these games know.", nameof(line));

        var (mana, tap, self, noun, another) = ("", false, false, (string?)null, false);
        foreach (var cost in costs)
        {
            if (cost == "{T}") tap = true;
            else if (cost.StartsWith('{')) mana += cost;
            else if (SacrificeOther().Match(cost) is { Success: true } other)
                (noun, another) = (other.Groups["noun"].Value, other.Groups["article"].Value == "another");
            else if (cost.StartsWith("Sacrifice ", StringComparison.Ordinal)) self = true;
            else throw new ArgumentException($"'{cost}' is no cost these games know.", nameof(line));
        }

        return new PrintedActivation(mana, tap, self, noun, another, draws, life,
            effect.Contains("only as a sorcery", StringComparison.Ordinal),
            effect.Contains("only once each turn", StringComparison.Ordinal),
            scry, surveil, mill, milling.Success && milling.Groups["who"].Value == "Each player mills") { Removal = removal };
    }
}

/// <summary>One activation of one printed line: the objects its costs ask for, the payment, and every seat before and after.</summary>
internal sealed class SimpleActivationGame
{
    private const string Defender = "creature with defender";

    // Each seat's permanents for a group line: the printed types, "black" and "indestructible".
    private static readonly (string Name, string Types, bool Black, bool Indestructible)[] Board =
    [
        ("Sol Ring", "artifacts", false, false), ("Grizzly Bears", "creatures", false, false),
        ("Walking Corpse", "creatures", true, false), ("Seal of Fire", "enchantments", false, false),
        ("Darksteel Myr", "artifacts creatures", false, true), ("Forest", "lands", false, false),
    ];

    private readonly List<(Player Seat, Permanent Permanent, bool Leaves)> _victims = [];
    private bool _sourceLeaves;

    private readonly TestGame _game;
    private readonly Player _you;
    private readonly Permanent _source;
    private readonly string _line;
    private readonly PrintedActivation _printed;
    private readonly List<Permanent> _fodder = [];
    private Dictionary<Player, Seen> _before = [];
    private object[] _offered = [];
    private bool? _sorcery;
    private bool _activated;
    private bool _usedUp;
    private Permanent[] _tapped = [];
    private Dictionary<Player, ICard[]> _libraries = [];

    private sealed record Seen(int Life, int Hand, int Library, int Graveyard, int Battlefield, int Exile);

    internal SimpleActivationGame(TestGame game, Player you, Permanent source, string line)
    {
        (_game, _you, _source, _line, _printed) = (game, you, source, line, PrintedActivation.Of(line));
    }

    internal PrintedActivation Printed => _printed;

    internal IReadOnlyList<Permanent> Fodder => _fodder;

    /// <summary>The objects and resources the printed costs ask for, one object more than the sacrifice takes.</summary>
    internal void Arrange(bool withMana = true)
    {
        // Cards to draw, look at and mill; every seat where the words name every player.
        foreach (var seat in _printed.EachPlayerMills ? _game.Players : [_you])
            for (var i = 0; i < 8; i++) _game.Place(seat, "Island", ZoneType.Library);
        if (_printed.Noun is { } noun)
            for (var i = 0; i < 2; i++) _fodder.Add(Matching(noun, i));
        if (_printed.Removal is { } removal) ArrangeGroup(removal);
        if (withMana && _printed.Mana.Length > 0) ManaPayment.Add(_game, _you, ManaPayment.Pay(_printed.Mana, 0, 0).Units);
        _source.ClearSummoningSickness();
        // A sorcery-speed activation is made on your own turn (CR 307.5, 602.5d).
        if (_printed.SorcerySpeed) _game.SetTurn(_you);
    }

    private void ArrangeGroup(PrintedGroup removal)
    {
        bool Takes(IEnumerable<string> types, bool black, bool indestructible) =>
            types.Intersect(removal.Nouns).Any() && (black || !removal.Black) && (removal.Exiles || !indestructible);
        foreach (var seat in _game.Players)
            foreach (var (name, types, black, indestructible) in Board)
                _victims.Add((seat, _game.Place(seat, name) is Permanent placed ? placed : throw new InvalidOperationException(name),
                    Takes(types.Split(' '), black, indestructible)));
        var own = new[] { (CardType.Artifact, "artifacts"), (CardType.Creature, "creatures"),
            (CardType.Enchantment, "enchantments"), (CardType.Land, "lands") }
            .Where(type => _source.HasType(type.Item1)).Select(type => type.Item2);
        _sourceLeaves = !removal.Other && !_printed.SacrificesSource && Takes(own, black: false, indestructible: false);
    }

    /// <summary>How many permanents the words take off the battlefield as the ability resolves.</summary>
    internal int Leaving => _victims.Count(victim => victim.Leaves) + (_sourceLeaves ? 1 : 0);

    // Each permanent the words take is in its owner's graveyard or exile; every other one stays (CR 400.3, 701.8a, 701.13a).
    private void CheckGroup(bool redirected)
    {
        if (_printed.Removal is not { } removal) return;
        var to = removal.Exiles != redirected ? ZoneType.Exile : ZoneType.Graveyard;
        foreach (var (seat, permanent, leaves) in _victims)
            permanent.Zone.Should().Be(leaves ? to : ZoneType.Battlefield, $"{seat.Name}'s {permanent.Name}: {_line}");
        if (_sourceLeaves) _source.Zone.Should().Be(to, _line);
    }

    private Permanent Matching(string noun, int index)
    {
        noun = noun.StartsWith("creature or token", StringComparison.Ordinal) ? "creature or token" : noun;
        return noun == Defender
            ? (Permanent)_game.Place(_you, "Wall of Omens")
            : TapNouns.Fodder(_game, _you, noun, index);
    }

    /// <summary>The installed ability of this line.</summary>
    internal ActivatedAbility? Ability()
    {
        var activated = _source.Abilities.OfType<ActivatedAbility>().ToArray();
        var matching = activated.Where(a => a.Definition is ActivatedAbilityDef
            { Effect: EffectDef.Draw or EffectDef.GainLife or EffectDef.LibraryLook or EffectDef.Mill
                or EffectDef.Destroy or EffectDef.Exile } frame
            && Majik.Core.CardText.Grammar.Engine.Start().Render(Majik.Core.CardText.NodeKind.Ability, frame with { SourceParagraph = null }) == _line).ToArray();
        return matching.FirstOrDefault() ?? (activated is [var only] ? only : null);
    }

    // A look is left to the scripted seat's default: scry puts every card it sees on the bottom, surveil into the
    // graveyard, so that a look that did not happen shows.
    internal async Task<bool> ActivateAsync(ActivatedAbility ability)
    {
        _libraries = _game.Players.ToDictionary(p => p, p => p.Zones.Library.GetCards().ToArray());
        _sorcery = ability.IsSorcerySpeed;
        _before = _game.Players.ToDictionary(p => p, Look);
        if (_fodder.Count > 0)
            _game.Script(_you).QueueChoice(candidates =>
            {
                _offered = [.. candidates];
                return [_fodder[0]];
            });
        var tapped = _game.Record<PermanentTappedEvent>();
        _activated = await _game.ActivateAsync(_you, ability);
        _tapped = [.. tapped.Select(e => e.Permanent)];
        _usedUp = ability.IsUsedUpOnTurn(_game.Context(_you).TurnNumber);
        _game.Script(_you).DiscardQueuedAnswers();
        return _activated;
    }

    /// <summary>Costs are paid and nothing has happened yet (CR 601.2h, 602.2b).</summary>
    internal void CheckPaid()
    {
        _activated.Should().BeTrue(_line);
        if (_printed.SacrificesSource) _source.Zone.Should().NotBe(ZoneType.Battlefield);
        else _source.IsTapped.Should().Be(_printed.TapsSource);
        if (_printed.Noun is not null)
        {
            _fodder[0].Zone.Should().NotBe(ZoneType.Battlefield, "the chosen permanent is sacrificed as the cost");
            _fodder[1].Zone.Should().Be(ZoneType.Battlefield);
        }

        _you.ManaPool.Total.Should().Be(0);
        foreach (var seat in _game.Players)
        {
            (seat.LifeTotal, seat.Zones.Hand.Count).Should().Be((_before[seat].Life, _before[seat].Hand), "nothing has resolved");
            seat.Zones.Library.GetCards().Should().Equal(_libraries[seat], "nothing has resolved");
        }
    }

    internal async Task PlayAsync()
    {
        if (Ability() is not { } ability) return;
        if (await ActivateAsync(ability)) await _game.ResolveAsync();
    }

    /// <summary>What the printed words say the activation did, to every seat.</summary>
    internal void Check(int? draws = null, int? life = null, int? seen = null, bool exiled = false, bool redirected = false)
    {
        _activated.Should().BeTrue(_line);
        _sorcery.Should().Be(_printed.SorcerySpeed);
        _usedUp.Should().Be(_printed.OnceEachTurn, "the turn's one use is spent only where the words limit it (CR 602.5b)");
        // The mana is in the pool already: only a {T} cost taps anything, and only the source.
        _tapped.Should().Equal(_printed.TapsSource ? [_source] : []);
        _you.ManaPool.Total.Should().Be(0);
        if (_printed.SacrificesSource) _source.Zone.Should().NotBe(ZoneType.Battlefield);
        else if (!_sourceLeaves) _source.IsTapped.Should().Be(_printed.TapsSource);
        CheckGroup(redirected);
        if (_printed.Noun is not null)
        {
            _fodder[0].Zone.Should().NotBe(ZoneType.Battlefield);
            _fodder[1].Zone.Should().Be(ZoneType.Battlefield, "one permanent is sacrificed");
            _offered.Should().Contain(_fodder[1]);
            if (_printed.Another) _offered.Should().NotContain(_source);
        }

        foreach (var seat in _game.Players)
        {
            var (before, after) = (_before[seat], Look(seat));
            var yours = ReferenceEquals(seat, _you);
            var drawn = yours ? draws ?? _printed.Draws : 0;
            after.Life.Should().Be(before.Life + (yours ? life ?? _printed.Life : 0), $"the life of {seat.Name}");
            after.Hand.Should().Be(before.Hand + drawn, $"the hand of {seat.Name}");
        }

        CheckLibraries(draws ?? _printed.Draws, seen, exiled);
    }

    /// <summary>Each seat's library and where its top cards went: a draw to the hand, a scried card to the bottom, a surveilled
    /// or milled card to the graveyard, and nothing at another seat.</summary>
    private void CheckLibraries(int draws, int? seen = null, bool exiled = false)
    {
        foreach (var seat in _game.Players)
        {
            var yours = ReferenceEquals(seat, _you);
            var before = _libraries[seat];
            var scried = yours && _printed.Scry > 0 ? Math.Min(seen ?? _printed.Scry, before.Length) : 0;
            var surveilled = yours && _printed.Surveil > 0 ? Math.Min(seen ?? _printed.Surveil, before.Length) : 0;
            var milled = yours || _printed.EachPlayerMills ? Math.Min(_printed.Mill, before.Length) : 0;
            var drawn = yours ? Math.Min(draws, before.Length) : 0;
            var gone = drawn + surveilled + milled;
            seat.Zones.Library.GetCards().Should().Equal(before.Skip(gone + scried).Concat(before.Skip(gone).Take(scried)),
                $"the library of {seat.Name}");
            foreach (var card in before.Skip(drawn).Take(surveilled + milled))
                card.Zone.Should().Be(exiled ? ZoneType.Exile : ZoneType.Graveyard, $"a card of {seat.Name} left their library");
        }
    }

    /// <summary>The instruction happened for the players the words name, and for no one else.</summary>
    internal void CheckResolved()
    {
        foreach (var seat in _game.Players)
            seat.LifeTotal.Should().Be(_before[seat].Life + (ReferenceEquals(seat, _you) ? _printed.Life : 0), $"the life of {seat.Name}");
        CheckLibraries(_printed.Draws);
        // A source moved by the test itself is not the words' doing.
        _sourceLeaves = false;
        CheckGroup(redirected: false);
    }

    private static Seen Look(Player seat) => new(seat.LifeTotal, seat.Zones.Hand.Count, seat.Zones.Library.Count,
        seat.Zones.Graveyard.Count, seat.Zones.Battlefield.Count, seat.Zones.Exile.Count);
}
