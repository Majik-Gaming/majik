using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(LifeGainReplacementFamily.FamilyName)]
[Trait("NotAGuard", "plays each gain replacement")]
public sealed partial class LifeGainReplacementInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(LifeGainReplacementFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame { get; } = new CardLineGame(Play);
    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    public static TheoryData<string> Cards() => Family.Cards();

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    public async Task EachPrintedReplacementChangesOnlyTheRightGain(string name)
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
        var line = Assert.Single(lines);
        var frame = Assert.IsType<LifeGainReplacementDef>(Assert.Single(Family.Define(line.Reading)!));
        var owner = game.Alice;
        var other = game.Bob;
        var source = game.Place(owner, name, ZoneType.Hand);
        game.AddMana(owner, "10WWUUBBRRGG");
        Assert.True(await game.CastAsync(owner, source));
        await game.ResolveAsync();

        foreach (var player in game.Players)
        {
            var life = player.LifeTotal;
            player.GainLife(3);
            var covered = frame.Whose == TriggerPlayer.APlayer || (frame.Whose == TriggerPlayer.You) == (owner == player);
            var delta = !covered ? 3 : frame.Change switch
            {
                LifeGainChange.Multiply => 3 * frame.Number,
                LifeGainChange.Add => 3 + frame.Number,
                LifeGainChange.GainNone => 0,
                LifeGainChange.LoseInstead => -3,
                _ => throw new InvalidOperationException(),
            };
            Assert.Equal(life + delta, player.LifeTotal);
        }

        game.Leave(source, ZoneType.Graveyard);
        var before = other.LifeTotal;
        other.GainLife(3);
        Assert.Equal(before + 3, other.LifeTotal);
    }

    [Fact]
    public void TenDoublersProduceOneGainWithoutAnOrderQuestion()
    {
        using var game = new TestGame();
        var player = game.Alice;
        for (var i = 0; i < 10; i++) game.Place(player, "Boon Reflection");
        var events = game.Record<LifeChangedEvent>();
        var questions = 0;
        game.Services.Replacements.OrderChooser = (_, _) => { questions++; return 0; };
        var life = player.LifeTotal;

        player.GainLife(1);

        Assert.Equal(life + 1024, player.LifeTotal);
        Assert.Single(events);
        Assert.Equal(0, questions);
    }
}
