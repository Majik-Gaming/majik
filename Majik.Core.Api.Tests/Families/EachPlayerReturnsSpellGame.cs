using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EachPlayerReturnsSpellGame : BoardSpellGame
{
    internal override string Row => EachPlayerReturnsSpellRow.Partition;
    internal override string Words => "each player returns a creature they control to its owner's hand";

    internal override IEnumerable<string> OtherWords =>
        [Words.Replace("a creature", "a land", StringComparison.Ordinal)];

    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var selected = words.Contains("a creature", StringComparison.Ordinal) ? "Grizzly Bears" : "Plains";
        var cards = game.Players.SelectMany(player => Enumerable.Range(0, casters.Count)
            .SelectMany(_ => new[] { Put(game, player, "Grizzly Bears"), Put(game, player, "Plains") })).ToArray();
        return new(() => string.Join(", ", cards.Select(card => $"{card.Name}: {card.Zone}")),
            string.Join(", ", cards.Select(card =>
                $"{card.Name}: {(card.Name == selected ? ZoneType.Hand : ZoneType.Battlefield)}")));
    }
}

public sealed class EachPlayerReturnsSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = EachPlayerReturnsSpellRow.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{new EachPlayerReturnsSpellGame().Words}"));

    [Theory]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task CurfewChecksEachCurrentBattlefieldAtResolution(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        var alice = game.Alice;
        var bob = game.Bob;
        var victims = game.Players.Select(seat => (Permanent)game.Place(seat, "Grizzly Bears")).ToList();
        var original = victims[1];
        var land = game.Place(bob, "Plains");
        var spell = game.Place(alice, "Curfew", ZoneType.Hand);
        game.AddMana(alice, "U");
        Assert.True(await game.CastAsync(alice, spell));

        if (scenario == Scenario.ControlChange)
            using (game.Game.EnterScope()) original.ChangeController(alice);
        if (scenario == Scenario.LastKnownInformation)
        {
            game.Leave(original, ZoneType.Exile);
            victims[1] = (Permanent)game.Place(bob, "Hill Giant");
        }
        if (scenario == Scenario.Replacement)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == original && move.ToZone == ZoneType.Hand,
                (move, _) => move with { ToZone = ZoneType.Exile }));
        if (scenario == Scenario.Copy)
        {
            victims.Add((Permanent)game.Place(bob, "Hill Giant"));
            await ScenarioKit.Cast(game, alice, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);
        }
        if (scenario == Scenario.ControlChange)
            game.Script(alice).QueueChoice(options => [Assert.Single(options, card => ReferenceEquals(card, original))]);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        foreach (var card in victims)
        {
            var expected = scenario == Scenario.ControlChange && card == victims[0] ? ZoneType.Battlefield
                : scenario == Scenario.Replacement && card == original ? ZoneType.Exile : ZoneType.Hand;
            Assert.Equal(expected, card.Zone);
            if (expected == ZoneType.Hand) Assert.Contains(card, card.Owner!.Zones.Hand.GetCards());
        }
        if (scenario == Scenario.LastKnownInformation) Assert.Equal(ZoneType.Exile, original.Zone);
    }
}
