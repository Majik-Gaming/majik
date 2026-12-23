using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Analyzers;

/// <summary>
/// CR 701.21a - a player can sacrifice only a permanent they control. The awaited sacrifices
/// (<see cref="Majik.Core.Primitives.Fx.SacrificeAsync(Majik.Core.Cards.ICard, Majik.Core.Abilities.ResolutionContext)"/>,
/// <c>SacrificeIfYouControlAsync</c>, <c>EachPlayer.SacrificeAsync</c>) ask that of the player named, in
/// <c>ZoneService.SacrificeAsync</c>. This fails on the ways round it: announcing a sacrifice elsewhere, and, where
/// card behaviour is written, the synchronous zone-service sacrifice (a cost's) or "sacrifice" spelled as a move to
/// the graveyard, which checks nothing and no "whenever you sacrifice" ability sees. The count is zero.
/// </summary>
[Trait("Category", "Guard")]
public sealed class UncheckedSacrificeGuardTests
{
    /// <summary>Folders where the effects of cards and keywords are written.</summary>
    private static readonly string[] Behaviour = ["CardData/", "Keywords/", "Definitions/", "Dungeons/", "Players/", "Primitives/"];

    // The mechanism itself: the one move behind Fx.MoveToGraveyard, and its game-less form.
    private const string Mechanism = "CardData/OracleSpellBinder.cs";

    private static readonly Regex Comment = new("//.*$", RegexOptions.Multiline);

    private static readonly Regex Bypass = new(
        @"MoveCard\w*\([^;]*?ZoneType\.Battlefield,\s*[\w.]*ZoneType\.Graveyard"
        + @"|MoveCardToAsync\([^;]*?ZoneType\.Graveyard"
        + @"|(?<![\w.])(zones?\w*|ZoneService)[?!]?\.Sacrifice\(");

    private static readonly Regex Announces = new(@"\bSacrificed\s*=\s*true\b");

    private static IEnumerable<(string Path, string Code)> Engine()
    {
        var core = Path.Combine(Ratchet.RepoRoot(), "Majik.Core");
        return Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: System.IO.Path.GetRelativePath(core, file).Replace('\\', '/'), Full: file))
            .Where(file => !file.Path.StartsWith("obj/", StringComparison.Ordinal) && !file.Path.StartsWith("bin/", StringComparison.Ordinal))
            .Select(file => (file.Path, Comment.Replace(File.ReadAllText(file.Full), "")));
    }

    [Fact]
    public void NoCardBehaviour_SacrificesPastTheControlCheck()
    {
        var offenders = Engine()
            .Where(file => file.Path != Mechanism && Behaviour.Any(folder => file.Path.StartsWith(folder, StringComparison.Ordinal)))
            .Where(file => Bypass.IsMatch(file.Code))
            .Select(file => file.Path)
            .ToList();

        offenders.Should().BeEmpty("\"sacrifice\" is Fx.SacrificeAsync (you), SacrificeIfYouControlAsync (a named player) "
            + "or EachPlayer.SacrificeAsync (CR 701.21a)");
    }

    [Fact]
    public void OnlyTheZoneService_AnnouncesASacrifice() =>
        Engine().Where(file => Announces.IsMatch(file.Code)).Select(file => file.Path)
            .Should().Equal("Services/ZoneService.cs");

    [Theory]
    [InlineData("await zoneService.MoveCardAsync(pick, ZoneType.Battlefield, ZoneType.Graveyard, rc, holder);", true)]
    [InlineData("zones.MoveCard(creature, ZoneType.Battlefield,\n ZoneType.Graveyard);", true)]
    [InlineData("zonesInPlay.Sacrifice(creature);", true)]
    [InlineData("await zones.MoveCardToAsync(pick, ZoneType.Graveyard, rc);", true)]
    [InlineData("await Fx.SacrificeAsync(pick, rc);", false)]
    [InlineData("await zoneService.MoveCardAsync(pick, ZoneType.Graveyard, ZoneType.Battlefield, ctx, holder);", false)]
    public void TheGuard_SeesEachWayRound(string code, bool caught) => Bypass.IsMatch(code).Should().Be(caught);
}
