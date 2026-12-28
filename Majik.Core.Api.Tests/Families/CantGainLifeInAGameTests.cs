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

[PlaysFamily(CantGainLifeFamily.FamilyName)]
[Trait("NotAGuard", "plays each standing gain prohibition")]
public sealed class CantGainLifeInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(CantGainLifeFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame { get; } = new CardLineGame(Play);
    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    public static TheoryData<string> Cards() => Family.Cards();

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    public async Task EachPrintedProhibitionBarsOnlyTheRightPlayers(string name)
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
        var frame = Assert.IsType<CantGainLifeDef>(Assert.Single(Family.Define(Assert.Single(lines).Reading)!));
        var owner = game.Alice;
        var source = game.Place(owner, name, ZoneType.Hand);
        game.AddMana(owner, "10WWUUBBRRGG");
        object[] targets = frame.EnchantedPlayer ? [game.Bob] : [];
        Assert.True(await game.CastAsync(owner, source, targets));
        await game.ResolveAsync();
        foreach (var player in game.Players)
        {
            var life = player.LifeTotal;
            player.GainLife(3);
            var blocked = frame.EnchantedPlayer ? player == game.Bob : frame.Whose == TriggerPlayer.APlayer || player != owner;
            Assert.Equal(life + (blocked ? 0 : 3), player.LifeTotal);
        }
        game.Leave(source, ZoneType.Graveyard);
        var before = game.Bob.LifeTotal;
        game.Bob.GainLife(3);
        Assert.Equal(before + 3, game.Bob.LifeTotal);
    }
}
