using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(OwnSpellCostFamily.FamilyName)]
public sealed partial class OwnSpellCostInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private sealed record Board(int Savings, ZoneType Zone, string[] Witnesses);
    private static readonly IReadOnlyDictionary<string, Board> Boards =
        new Dictionary<string, Board>(StringComparer.Ordinal)
        {
            ["Academy Journeymage"] = new(1, ZoneType.Battlefield, ["Spellstutter Sprite"]),
            ["Chill of the Grave"] = new(1, ZoneType.Battlefield, ["Walking Corpse"]),
            ["Chitin Gravestalker"] = new(1, ZoneType.Graveyard, ["Ornithopter"]),
            ["Cloak and Phaser"] = new(2, ZoneType.Battlefield, ["Forest", "Forest", "Island"]),
            ["Cryptic Serpent"] = new(2, ZoneType.Graveyard, ["Opt", "Divination"]),
            ["Daybreak Chimera"] = new(2, ZoneType.Battlefield, ["White Knight"]),
            ["Deadly Alliance"] = new(2, ZoneType.Battlefield, ["Universal Automaton", "Spellstutter Sprite"]),
            ["Diamond Weapon"] = new(2, ZoneType.Graveyard, ["Forest", "Grizzly Bears", "Opt"]),
            ["Drag to the Roots"] = new(2, ZoneType.Graveyard, ["Forest", "Grizzly Bears", "Opt", "Welding Jar"]),
            ["Drag to the Underworld"] = new(2, ZoneType.Battlefield, ["Black Knight"]),
            ["Dusk Feaster"] = new(2, ZoneType.Graveyard, ["Forest", "Grizzly Bears", "Opt", "Welding Jar"]),
            ["Fungal Colossus"] = new(2, ZoneType.Battlefield, ["Forest", "Forest", "Island"]),
            ["Ghalta the Unstoppable"] = new(3, ZoneType.Battlefield, ["Hill Giant"]),
            ["Ghoultree"] = new(2, ZoneType.Graveyard, ["Grizzly Bears", "Hill Giant"]),
            ["Igneous Elemental"] = new(2, ZoneType.Graveyard, ["Forest"]),
            ["Journey to Oblivion"] = new(2, ZoneType.Battlefield, ["Universal Automaton", "Spellstutter Sprite"]),
            ["Leyline Binding"] = new(2, ZoneType.Battlefield, ["Hallowed Fountain", "Hallowed Fountain"]),
            ["Machine Over Matter"] = new(1, ZoneType.Battlefield, ["Ornithopter"]),
            ["Marshmist Titan"] = new(2, ZoneType.Battlefield, ["Black Knight"]),
            ["Mistmeadow Council"] = new(1, ZoneType.Battlefield, ["Goldmeadow Stalwart"]),
            ["Molderhulk"] = new(2, ZoneType.Graveyard, ["Grizzly Bears", "Hill Giant"]),
            ["Molten Monstrosity"] = new(3, ZoneType.Battlefield, ["Hill Giant"]),
            ["Of One Mind"] = new(2, ZoneType.Battlefield, ["Elite Vanguard", "Grizzly Bears"]),
            ["Ore-Scale Guardian"] = new(2, ZoneType.Graveyard, ["Forest", "Island"]),
            ["Overwhelming Remorse"] = new(2, ZoneType.Graveyard, ["Grizzly Bears", "Hill Giant"]),
            ["Pearl of Wisdom"] = new(1, ZoneType.Battlefield, ["Thieving Otter", "Thieving Otter"]),
            ["Rumbleweed"] = new(2, ZoneType.Graveyard, ["Forest", "Island"]),
            ["Scour the Laboratory"] = new(2, ZoneType.Graveyard, ["Forest", "Grizzly Bears", "Opt", "Welding Jar"]),
            ["Sea Gate Colossus"] = new(2, ZoneType.Battlefield, ["Universal Automaton", "Spellstutter Sprite"]),
            ["Shatterskull Minotaur"] = new(2, ZoneType.Battlefield, ["Universal Automaton", "Spellstutter Sprite"]),
            ["Spoils of Adventure"] = new(2, ZoneType.Battlefield, ["Universal Automaton", "Spellstutter Sprite"]),
            ["Squash"] = new(3, ZoneType.Battlefield, ["Hill Giant"]),
            ["Stoic Rebuttal"] = new(1, ZoneType.Battlefield, ["Ornithopter", "Welding Jar", "Memnite"]),
            ["Stratadon"] = new(2, ZoneType.Battlefield, ["Forest", "Island"]),
            ["Tentative Connection"] = new(3, ZoneType.Battlefield, ["Goblin Trailblazer"]),
            ["Venom's Hunger"] = new(2, ZoneType.Battlefield, ["A.I.M. Bot"]),
            ["Visions of Villainy"] = new(1, ZoneType.Battlefield, ["A.I.M. Bot"]),
            ["Winged Words"] = new(1, ZoneType.Battlefield, ["Suntail Hawk"]),
            ["Wizard's Retort"] = new(1, ZoneType.Battlefield, ["Spellstutter Sprite"]),
            ["Wrath of the Bloodmane"] = new(1, ZoneType.Battlefield, ["Isamaru, Hound of Konda"]),
            ["Writhing Necromass"] = new(2, ZoneType.Graveyard, ["Grizzly Bears", "Hill Giant"]),
            ["Yavimaya Sojourner"] = new(2, ZoneType.Battlefield, ["Forest", "Island"]),
        };

    private sealed record TurnFact(int Savings, string Event, int Occurrences = 1);

    private static readonly IReadOnlyDictionary<string, TurnFact> History =
        new Dictionary<string, TurnFact>(StringComparer.Ordinal)
        {
            ["Bone Picker"] = new(3, "death"),
            ["Diregraf Rebirth"] = new(1, "death"),
            ["Dreaded Bat-Cloud"] = new(3, "death"),
            ["Focus the Mind"] = new(2, "cast"),
            ["Gigastorm Titan"] = new(3, "cast"),
            ["Gwaihir the Windlord"] = new(2, "draw", 2),
            ["Inspired Fire"] = new(1, "draw"),
            ["Mortality Spear"] = new(2, "life"),
            ["Purple Worm"] = new(2, "death"),
            ["Sanguine Indulgence"] = new(3, "life"),
            ["Traxos, Academy Guardian"] = new(2, "cast"),
        };

    private static readonly IReadOnlyDictionary<string, int> Attacks = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Rowdy Research"] = 2,
        ["Search Party Captain"] = 2,
        ["Siren Reaver"] = 1,
        ["The Mary Janes"] = 2,
        ["Witchstalker Frenzy"] = 2,
    };

    private static readonly string[] Special =
        ["Assassin's Ink", "Avatar of Fury", "Avatar of Will", "Demilich", "Discontinuity", "Hollow One", "Huskburster Swarm", "Khalni Hydra", "Oakhame Adversary", "Prehistoric Turtlesaurus", "Stormwing Entity"];

    public static bool Plays(CardEntity card, PrintedLine line) =>
        OptionalCastPriceInAGameTests.IsBargainReduction(card, line)
        || TargetSpellPriceInAGameTests.CoversOwnPrice(card.Name) || TargetPriceReleaseGames.Covers(card.Name)
        || Boards.ContainsKey(card.Name) || History.ContainsKey(card.Name) || Attacks.ContainsKey(card.Name) || Special.Contains(card.Name)
        || HasPrintedFact(card, line) || LifeReduction(card, line) is not null
        || ControlledSubtypePresenceReductionInAGameTests.Plays(card, line)
        || AttackedOpponentsReductionLineGames.LineGame.CanPlay(card.Name);

    private static readonly OwnSpellCostFamily Reader = new();

    internal static bool PlaysCost(CardEntity card, PrintedLine line) =>
        Plays(card, line) && Reader.Read(card, line) is not null;

    public static IPlaysLine LineGame => new CardLineGame((card, lines) =>
        OptionalCastPriceInAGameTests.IsBargain(card)
            ? new OptionalCastPriceInAGameTests().PlaysTheOptionalPrice(card)
            : TargetSpellPriceInAGameTests.CoversOwnPrice(card)
            ? TargetSpellPriceInAGameTests.OwnPrice(card)
            : TargetPriceReleaseGames.Covers(card)
            ? TargetPriceReleaseGames.Play(card, 2)
            : AttackedOpponentsReductionLineGames.LineGame.CanPlay(card)
            ? AttackedOpponentsReductionLineGames.LineGame.Play(card, lines)
            : Boards.ContainsKey(card) || History.ContainsKey(card) || Attacks.ContainsKey(card) || Special.Contains(card)
                || HasPrintedFact(EmbeddedCardRepository.Shared.GetByName(card)!)
                || LifeReductionOf(card) is not null
                ? Play(card) : ControlledSubtypePresenceReductionInAGameTests.LineGame.Play(card, lines));

    private static (int Life, int Savings)? LifeReduction(CardEntity row, PrintedLine line) =>
        Reader.Read(row, line) is { } reading && Reader.DefineOn(row, reading) is
            [CostModifierDef { Operation: CostOperation.Reduce, Amount: null, Requirement: ConditionDef.PlayerCount
                { Who: ConditionDef.CountSubject.You, Measure: ConditionDef.CountMeasure.Life,
                    Comparison: ConditionDef.CountComparison.AtMost, Count: var life }, Generic: var savings }]
            ? (life, savings) : null;

    private static (int Life, int Savings)? LifeReductionOf(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { } row
            ? PrintedLines.Of(row).Select(line => LifeReduction(row, line)).FirstOrDefault(match => match is not null)
            : null;

    public static TheoryData<string> Cards()
    {
        var rows = new TheoryData<string>();
        var generated = GeneratedCardInventory.Names.Where(name => HasPrintedFact(EmbeddedCardRepository.Shared.GetByName(name)!));
        foreach (var card in Boards.Keys.Concat(History.Keys).Concat(Attacks.Keys).Concat(Special).Concat(generated).Distinct())
            rows.Add(card);
        return rows;
    }

    [MemberData(nameof(Cards))]
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task TheOfferChangesWithThePrintedFact(string card)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            await Play(card);
        }
    }

    private static async Task Play(string name)
    {
        if (name == "Hollow One")
        {
            await new DiscardHistoryCostModifiersInAGameTests(new NoOutput()).ACycledCardCountsOnce_AndADiscardOnTop();
            return;
        }
        if (name == "Demilich")
        {
            await new TurnHistoryCostModifiersInAGameTests(new NoOutput()).Demilich_TakesBlueOff_ForItsCastersInstantsAndSorceriesThisTurn();
            return;
        }
        if (name == "Stormwing Entity")
        {
            await new TurnHistoryCostModifiersInAGameTests(new NoOutput()).StormwingEntity_AfterAnInstant_CostsOneAndU_ScriesOnce_AndHasProwess();
            return;
        }

        using var game = Table.New(deck: ["Island", "Island", "Island", "Island"]);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var printed = ManaCost.Parse(spell.ManaCost!);
        string Price() => Quote(game, spell);
        void Less(int savings) => Assert.Equal(printed.WithGeneric(Math.Max(0, printed.Generic - savings)).ToBraceString(), Price());

        if (LifeReductionOf(name) is { } reduction)
        {
            game.Alice.LifeTotal = reduction.Life + 1;
            Less(0);
            game.Alice.LifeTotal = reduction.Life;
            Less(reduction.Savings);
            return;
        }

        if (Boards.TryGetValue(name, out var board))
        {
            Less(0);
            foreach (var witness in board.Witnesses) game.Place(game.Alice, witness, board.Zone);
            Less(board.Savings);
            return;
        }

        if (History.TryGetValue(name, out var history))
        {
            for (var n = 0; n < history.Occurrences; n++)
            {
                Less(0);
                await MakeFact(game, history.Event);
            }
            Less(history.Savings);
            return;
        }

        if (PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!)
            .Select(line => ReadPrintedFact(line.Text)).FirstOrDefault(fact => fact is not null) is { } printedFact)
        {
            Less(0);
            if (printedFact.OpponentGraveyard is { } threshold)
            {
                for (var i = 0; i < threshold; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
                foreach (var opponent in game.Players.Skip(1))
                    for (var i = 1; i < threshold; i++) game.Place(opponent, "Forest", ZoneType.Graveyard);
                Less(0);
                game.Place(game.Players[^1], "Forest", ZoneType.Graveyard);
            }
            else await MakeFact(game, "cast");
            Less(printedFact.Savings);
            return;
        }

        if (Attacks.TryGetValue(name, out var attacks))
        {
            var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            var second = (Permanent)game.Place(game.Alice, "Hill Giant");
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
            var observed = false;
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
            {
                Less(attacks);
                observed = true;
                return PriorityAction.Pass;
            });
            Less(0);
            await game.RunTurnAsync(game.Alice);
            Assert.True(observed);
            return;
        }

        switch (name)
        {
            case "Assassin's Ink":
                Less(0);
                game.Place(game.Alice, "Ornithopter");
                Less(1);
                game.Place(game.Alice, "Seal of Fire");
                Less(2);
                break;
            case "Avatar of Fury":
                var landController = game.Players.Count > 2 ? game.Carol : game.Bob;
                for (var i = 0; i < 6; i++) game.Place(landController, "Mountain");
                Less(0);
                game.Place(landController, "Island");
                Less(6);
                break;
            case "Avatar of Will":
                Less(6);
                foreach (var opponent in game.Players.Where(player => player != game.Alice))
                    game.Place(opponent, "Forest", ZoneType.Hand);
                Less(0);
                break;
            case "Discontinuity":
                var other = game.Place(game.Bob, name, ZoneType.Hand);
                var seen = false;
                game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
                {
                    Assert.Equal("{1}{U}", Price());
                    Assert.Equal("{3}{U}{U}{U}", Quote(game, other, game.Bob));
                    seen = true;
                    return PriorityAction.Pass;
                });
                await game.RunTurnAsync(game.Alice);
                Assert.True(seen);
                break;
            case "Huskburster Swarm":
                Less(0);
                game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
                game.Place(game.Alice, "Hill Giant", ZoneType.Exile);
                game.Place(game.Bob, "Hill Giant", ZoneType.Exile);
                Less(2);
                break;
            case "Oakhame Adversary":
                game.Place(game.Alice, "Grizzly Bears");
                Less(0);
                game.Place(game.Players.Count > 2 ? game.Carol : game.Bob, "Grizzly Bears");
                Less(2);
                break;
            case "Prehistoric Turtlesaurus":
                var witness = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                Less(0);
                Majik.Core.Services.CountersService.Add(witness, Majik.Core.Counters.CounterType.PlusOnePlusOne);
                Less(1);
                break;
            case "Khalni Hydra":
                Less(0);
                game.Place(game.Alice, "Grizzly Bears");
                game.Place(game.Alice, "Llanowar Elves");
                game.Place(game.Bob, "Grizzly Bears");
                Assert.Equal("{G}{G}{G}{G}{G}{G}", Price());
                break;
            default:
                throw new InvalidOperationException($"No cost game for {name}.");
        }
    }

    private sealed record PrintedFact(int Savings, int? OpponentGraveyard);

    private static bool HasPrintedFact(CardEntity card, PrintedLine? line = null) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null && (line is null
            ? PrintedLines.Of(card).Any(printed => HasPrintedFact(card, printed))
            : ReadPrintedFact(line.Text) is not null);

    private static PrintedFact? ReadPrintedFact(string words)
    {
        var match = Regex.Match(words, @"^This spell costs \{(?<saves>\d+)\} less to cast if (?<condition>.+)\.$",
            RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        var savings = int.Parse(match.Groups["saves"].Value, CultureInfo.InvariantCulture);
        var condition = match.Groups["condition"].Value;
        if (condition == "you've cast another spell this turn") return new(savings, null);
        var graveyard = Regex.Match(condition, @"^an opponent has (?<count>[a-z]+) or more cards in their graveyard$",
            RegexOptions.CultureInvariant);
        return graveyard.Success && CardCount.Read(graveyard.Groups["count"].Value + " cards", extended: true) is { } count
            ? new(savings, count) : null;
    }

    private static string Quote(TestGame game, Card spell, Players.Player? caster = null)
    {
        caster ??= game.Alice;
        return Assert.Single(CastOptions.Candidates(caster, game.Context(caster)),
            offer => ReferenceEquals(offer.Card, spell) && offer.Kind == CastOptions.NormalKind).ManaCost.ToBraceString();
    }

    private static async Task MakeFact(TestGame game, string fact)
    {
        switch (fact)
        {
            case "death":
                var creature = game.Place(game.Bob, "Grizzly Bears");
                var removal = game.Place(game.Alice, "Murder", ZoneType.Hand);
                game.AddMana(game.Alice, "1BB");
                Assert.True(await game.CastAsync(game.Alice, removal, creature));
                await game.ResolveAsync();
                break;
            case "cast":
                var jar = game.Place(game.Alice, "Welding Jar", ZoneType.Hand);
                Assert.True(await game.CastAsync(game.Alice, jar));
                await game.ResolveAsync();
                break;
            case "draw":
                var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
                game.AddMana(game.Alice, "U");
                Assert.True(await game.CastAsync(game.Alice, opt));
                await game.ResolveAsync();
                break;
            case "life":
                game.Alice.GainLife(3);
                break;
            default:
                throw new ArgumentException($"No turn fact named {fact}.", nameof(fact));
        }
    }
}
