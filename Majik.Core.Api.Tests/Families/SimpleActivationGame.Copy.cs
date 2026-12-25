using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[Subject] becomes a copy of [another ]target [noun] until end of turn[, except ...]", read here from the
/// words. <see cref="Name"/> is the name an exception states.</summary>
internal sealed partial record CopyWords(string Noun, bool Another, string? Name, bool NotLegendary, bool RobotArtifact)
{
    [GeneratedRegex(@"^.+? becomes a copy of (?<another>another )?target (?<noun>.+?) until end of turn(?<except>, except .+)?$")]
    private static partial Regex Becoming();

    [GeneratedRegex(@"(?:his|its) name is (?<name>.+)$")]
    private static partial Regex Named();

    internal static CopyWords? Of(string instruction)
    {
        if (Becoming().Match(instruction) is not { Success: true } match) return null;
        var except = match.Groups["except"].Value;
        var named = Named().Match(except);
        return new CopyWords(match.Groups["noun"].Value, match.Groups["another"].Success,
            named.Success ? named.Groups["name"].Value : null,
            except.Contains("isn't legendary", StringComparison.Ordinal),
            except.Contains("Robot artifact", StringComparison.Ordinal));
    }
}

internal sealed partial class SimpleActivationGame
{
    private string _ownName = "";

    // A permanent only the whole noun names, and one the words do not name: another player's creature where they say "you
    // control".
    private void ArrangeCopied(CopyWords copy)
    {
        _ownName = _source.Name;
        var foe = _game.Players.First(p => !ReferenceEquals(p, _you));
        var yours = copy.Noun == "creature you control";
        // Legendary, so that "isn't legendary" added or dropped shows.
        var named = copy.Noun.Contains("artifact", StringComparison.Ordinal) ? "Mox Amber" : "Isamaru, Hound of Konda";
        _chosen = (Permanent)_game.Place(yours ? _you : foe, named);
        _decoy = yours ? (Permanent)_game.Place(foe, "Grizzly Bears") : null;
    }

    // CR 707.2, 707.9: the copiable values of the chosen permanent with the stated exceptions, or nothing where the source
    // is no longer that object (CR 400.7).
    private void CheckCopy(bool sourceLeft)
    {
        if (_printed.Copies is not { } copy) return;
        var view = _game.Services.Effects.Compute(_source);
        if (sourceLeft)
        {
            _source.Name.Should().Be(_ownName, _line);
            return;
        }

        // CR 704.5j: where the source was given to the player who controls the legend, only one of the two stays.
        if (!copy.NotLegendary && copy.Name is null && _chosen!.HasSupertype(CardSupertype.Legendary))
        {
            var stay = new[] { _source, _chosen }.Where(p => p.Zone == ZoneType.Battlefield).ToArray();
            stay.Should().NotBeEmpty(_line);
            if (stay.Length == 1) return;
            _source.Controller.Should().NotBeSameAs(_chosen.Controller, _line);
        }

        var target = _game.Services.Effects.Compute(_chosen!);
        view.Name.Should().Be(copy.Name ?? target.Name, _line);
        target.Types.Should().BeSubsetOf(view.Types, _line);
        view.Types.Contains(CardType.Artifact).Should()
            .Be(copy.RobotArtifact || target.Types.Contains(CardType.Artifact), _line);
        view.Subtypes.Contains(CardSubtype.Robot).Should().Be(copy.RobotArtifact, _line);
        view.Supertypes.Contains(CardSupertype.Legendary).Should()
            .Be(!copy.NotLegendary && target.Supertypes.Contains(CardSupertype.Legendary), _line);
        if (target.Types.Contains(CardType.Creature))
            (_source.GetEffectivePower(), _source.GetEffectiveToughness()).Should()
                .Be((_chosen!.GetEffectivePower(), _chosen.GetEffectiveToughness()), _line);
    }
}
