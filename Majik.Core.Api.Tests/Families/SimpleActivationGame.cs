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
/// What one printed line "[costs]: Draw a card." or "[costs]: You gain 1 life." asks, read here from its words and never
/// from the engine's reading of it. A new cost adds its arrangement to <see cref="SimpleActivationGame"/>; a new
/// instruction adds its words and what it changes.
/// </summary>
internal sealed partial record PrintedActivation(
    string Mana, bool TapsSource, bool SacrificesSource, string? Noun, bool Another, int Draws, int Life, bool SorcerySpeed, bool OnceEachTurn)
{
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
        var draws = Draw().Match(instruction) is { Success: true } draw
            ? draw.Groups["n"].Value switch { "a" => 1, "two" => 2, "three" => 3, "four" => 4, _ => 5 } : 0;
        var life = Gain().Match(instruction) is { Success: true } gain
            ? int.Parse(gain.Groups["n"].Value, CultureInfo.InvariantCulture) : 0;
        if (draws == 0 && life == 0) throw new ArgumentException($"'{instruction}' is no instruction these games know.", nameof(line));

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
            effect.Contains("only once each turn", StringComparison.Ordinal));
    }
}

/// <summary>One activation of one printed line: the objects its costs ask for, the payment, and every seat before and after.</summary>
internal sealed class SimpleActivationGame
{
    private const string Defender = "creature with defender";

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
        for (var i = 0; i < 8; i++) _game.Place(_you, "Island", ZoneType.Library);
        if (_printed.Noun is { } noun)
            for (var i = 0; i < 2; i++) _fodder.Add(Matching(noun, i));
        if (withMana && _printed.Mana.Length > 0) ManaPayment.Add(_game, _you, ManaPayment.Pay(_printed.Mana, 0, 0).Units);
        _source.ClearSummoningSickness();
        // A sorcery-speed activation is made on your own turn (CR 307.5, 602.5d).
        if (_printed.SorcerySpeed) _game.SetTurn(_you);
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
        var matching = activated.Where(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.Draw or EffectDef.GainLife } frame
            && Majik.Core.CardText.Grammar.Engine.Start().Render(Majik.Core.CardText.NodeKind.Ability, frame with { SourceParagraph = null }) == _line).ToArray();
        return matching.FirstOrDefault() ?? (activated is [var only] ? only : null);
    }

    internal async Task<bool> ActivateAsync(ActivatedAbility ability)
    {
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
            (seat.LifeTotal, seat.Zones.Hand.Count).Should().Be((_before[seat].Life, _before[seat].Hand), "nothing has resolved");
    }

    internal async Task PlayAsync()
    {
        if (Ability() is not { } ability) return;
        if (await ActivateAsync(ability)) await _game.ResolveAsync();
    }

    /// <summary>What the printed words say the activation did, to every seat.</summary>
    internal void Check(int? draws = null, int? life = null)
    {
        _activated.Should().BeTrue(_line);
        _sorcery.Should().Be(_printed.SorcerySpeed);
        _usedUp.Should().Be(_printed.OnceEachTurn, "the turn's one use is spent only where the words limit it (CR 602.5b)");
        // The mana is in the pool already: only a {T} cost taps anything, and only the source.
        _tapped.Should().Equal(_printed.TapsSource ? [_source] : []);
        _you.ManaPool.Total.Should().Be(0);
        if (_printed.SacrificesSource) _source.Zone.Should().NotBe(ZoneType.Battlefield);
        else _source.IsTapped.Should().Be(_printed.TapsSource);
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
            after.Library.Should().Be(before.Library - drawn, $"the library of {seat.Name}");
        }
    }

    /// <summary>The instruction happened for the player who activated, and for no one else.</summary>
    internal void CheckResolved()
    {
        foreach (var seat in _game.Players)
        {
            var yours = ReferenceEquals(seat, _you);
            (seat.LifeTotal, seat.Zones.Library.Count).Should().Be(
                (_before[seat].Life + (yours ? _printed.Life : 0), _before[seat].Library - (yours ? _printed.Draws : 0)),
                $"the life and library of {seat.Name}");
        }
    }

    private static Seen Look(Player seat) => new(seat.LifeTotal, seat.Zones.Hand.Count, seat.Zones.Library.Count,
        seat.Zones.Graveyard.Count, seat.Zones.Battlefield.Count, seat.Zones.Exile.Count);
}
