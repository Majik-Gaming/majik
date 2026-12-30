using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays each "You have hexproof/shroud" line: who can target its controller while the card is on the
/// battlefield and after it leaves (CR 702.11c, 702.18a).</summary>
[PlaysFamily(PlayerKeywordFamily.FamilyName)]
[Trait("NotAGuard", "plays each keyword a permanent gives its controller")]
public sealed class PlayerKeywordInAGameTests
{
    private const string Bolt = "Lightning Bolt";

    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(PlayerKeywordFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame { get; } = new CardLineGame(Play, containedFaults: true);
    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    public static TheoryData<string> Cards() => Family.Cards();

    [ExpectsContainedFault] // a cast at a player who can't be targeted is refused (CR 601.2c)
    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    public async Task EachGiftProtectsItsControllerOnlyWhileTheCardIsThere(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var seating = Table.SeatAtLeast(seats);
            await Play(name, Family.LinesOf(name));
        }
    }

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New();
        // What is expected comes from the printed words, never from the definition under test.
        var hexproof = Assert.Single(lines).Text.Contains("hexproof", StringComparison.Ordinal);
        var owner = game.Alice;
        var source = game.Place(owner, name, ZoneType.Hand);
        game.AddMana(owner, "10WWUUBBRRGG");
        Assert.True(await game.CastAsync(owner, source));
        await game.ResolveAsync();

        // Every opponent is refused (CR 702.11c), and nobody else was given anything.
        foreach (var opponent in game.Players.Where(player => player != owner))
        {
            Assert.False(opponent.HasHexproof || opponent.HasShroud);
            Assert.False(await Bolts(game, opponent, at: owner));
        }

        var life = owner.LifeTotal;
        var itself = await Bolts(game, owner, at: owner);
        Assert.Equal(hexproof, itself);
        await game.ResolveAsync();
        Assert.Equal(life - (itself ? 3 : 0), owner.LifeTotal);

        game.Leave(source, ZoneType.Graveyard);
        life = owner.LifeTotal;
        Assert.True(await Bolts(game, game.Bob, at: owner));
        await game.ResolveAsync();
        Assert.Equal(life - 3, owner.LifeTotal);
    }

    private static async Task<bool> Bolts(TestGame game, Core.Players.Player caster, Core.Players.Player at)
    {
        var bolt = game.Place(caster, Bolt, ZoneType.Hand);
        game.AddMana(caster, "R");
        return await game.CastAsync(caster, bolt, at);
    }
}
