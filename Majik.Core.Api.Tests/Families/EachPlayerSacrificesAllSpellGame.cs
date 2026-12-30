using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the "each player sacrifices all ..." row: every player has permanents of the words' kind and others,
/// and exactly the ones the printed words name are sacrificed (CR 101.4, 105.2, 701.21a).</summary>
internal sealed class EachPlayerSacrificesAllSpellGame : BoardSpellGame
{
    private static readonly string[] Samples = ["Grizzly Bears", "Glorious Anthem", "Mind Stone", "Memnite"];

    internal override string Row => EachPlayerSacrificesAllSpellRow.Partition;
    internal override string Words => "each player sacrifices all permanents they control that are one or more colors";

    internal override IEnumerable<string> OtherWords =>
    [
        "each player sacrifices all permanents they control",
        "each player sacrifices all creatures they control that are one or more colors",
        "each player sacrifices all creatures they control",
    ];

    internal override bool SharesItsBoardWithMutants => true;

    /// <summary>Whether the printed words name the card, from its type line and mana cost alone (CR 105.2, 205.2a).</summary>
    internal static bool Names(string words, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var noun = words["each player sacrifices all ".Length..].Split(' ', 2)[0].TrimEnd('s', '.');
        if (noun != "permanent" && !row.TypeLine.Contains(noun, StringComparison.OrdinalIgnoreCase)) return false;
        return !words.Contains("one or more colors", StringComparison.Ordinal)
            || "WUBRG".Any(letter => row.ManaCost?.Contains(letter, StringComparison.Ordinal) == true);
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var cards = casters.Append(foe).Distinct().SelectMany(player => Samples.Select(name => Put(game, player, name))).ToArray();
        return new(() => string.Join(", ", cards.Select(card => $"{card.Name}: {card.Zone}")),
            string.Join(", ", cards.Select(card =>
                $"{card.Name}: {(Names(words, card.Name) ? ZoneType.Graveyard : ZoneType.Battlefield)}")));
    }
}

public sealed class EachPlayerSacrificesAllRowProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = EachPlayerSacrificesAllSpellRow.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{new EachPlayerSacrificesAllSpellGame().Words}"));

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
    public async Task ThePrintedInstructionTakesWhatEveryPlayerControlsAsItResolves(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        game.SetTurn(game.Alice);
        var colored = game.Players.Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToList();
        var colorless = game.Players.Select(player => (Permanent)game.Place(player, "Mind Stone")).ToArray();
        if (scenario == Scenario.ControlChange)
            using (game.Game.EnterScope()) colored[1].ChangeController(game.Alice);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        await Cast(game);

        // CR 608.2h: the permanents are found as the spell resolves, not as it was cast.
        if (scenario == Scenario.LastKnownInformation)
        {
            using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(colored[0], ZoneType.Exile);
            colored.Add((Permanent)game.Place(game.Bob, "Hill Giant"));
        }
        if (scenario == Scenario.Replacement)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == colored[1] && move.ToZone == ZoneType.Graveyard,
                (move, _) => move with { ToZone = ZoneType.Exile }));
        // The copy takes them all, so the original finds nothing left to take.
        if (scenario == Scenario.Copy)
            await ScenarioKit.Cast(game, game.Alice, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);

        await game.ResolveAsync();

        for (var i = 0; i < colored.Count; i++)
        {
            var expected = scenario == Scenario.LastKnownInformation && i == 0
                || scenario == Scenario.Replacement && i == 1 ? ZoneType.Exile : ZoneType.Graveyard;
            colored[i].Zone.Should().Be(expected, $"{colored[i].Name} {i}");
        }
        colorless.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        sacrificed.Should().HaveCount(colored.Count - (scenario == Scenario.LastKnownInformation ? 1 : 0),
            "each is sacrificed once");
        if (scenario == Scenario.ControlChange)
        {
            game.Bob.Zones.Graveyard.GetCards().Should().Contain(colored[1], "it goes to its owner's graveyard");
            sacrificed.Should().Contain(e => e.SacrificedCard == colored[1] && e.SacrificingPlayer == game.Alice);
        }
    }

    private static async Task Cast(TestGame game)
    {
        var family = new InstructionSpellFamily();
        var words = "Each player sacrifices all permanents they control that are one or more colors.";
        var host = new CardEntity { Name = "Dust fixture", TypeLine = "Instant", ManaCost = "{1}", OracleText = words };
        var spell = family.DefineSpell(family.Read(host, words)!)!;
        var definition = CardDefinition.Instant(host.Name, "{1}").Spell(_ => { }, spell.Effect).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "C");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
    }
}
