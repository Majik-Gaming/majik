using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.NodePilot;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "You draw two cards and lose 2 life." and "Target player loses 4 life and you gain 4 life." as a paragraph of an instant
/// or sorcery: every card that prints such a line is cast in a real game, and what happens is worked out here from the
/// printed words, not from the reader. The instructions are done in the order printed (CR 608.2c).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed partial class OrderedStepsSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new OrderedStepsSpellInAGameTests().EveryCard_DoesItsInstructionsInThePrintedOrder(name));

    private const string FamilyName = "ordered-steps-spell";
    private const string Mana = "BBBBBBBBBBWWWUUUURRRGGG";
    private const int TaxX = 3;
    private const string CountedTapThenScry = "Tap X target creatures. Scry 1.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame()
    {
        string[] expected =
        ["Absorb", "Absorb Vis", "Accumulated Knowledge", "Aerial Predation", "Agonizing Syphon", "Ambition's Cost", "Ancient Craving",
            "Anguished Unmaking", "Appetite for the Unnatural", "Artisan's Sorrow", "Auspicious Arrival",
            "Bake into a Pie", "Banishing Betrayal", "Battlewise Valor", "Big Score", "Bolt of Keranos", "Bontu's Last Reckoning",
            "Bonecrusher Giant // Stomp", "Brainstorm", "Brainsurge",
            "Break Down", "Broadside Barrage", "Broken Bond", "Brush with Death", "Burning Wish", "Calming Verse", "Calamitous Tide", "Cloak and Phaser", "Coming In Hot",
            "Condescend", "Contract Killing", "Covenant of Blood", "Crack Open", "Cruel Bargain", "Cruel Finality", "Cruel Truths", "Cruel Tutor",
            "Cunning Wish", "Death Wish",             "Crushing Disappointment", "Cursebreak", "Daring Escape", "Dark Nourishment", "Dark Offering", "Deadly Derision",
            "Deadly Dispute", "Deduce", "Deliberate", "Demon's Due", "Deny Entry", "Depths of Desire",
            "Desperate Lunge", "Diresight", "Dissolve", "Douse in Gloom", "Drain the Well",
            "Dramatic Rescue", "Dreams of Laguna", "Eat to Extinction", "Electrodominance", "Embrace the Paradox",
            "Eriette's Lullaby", "Essence Drain", "Essence Extraction", "Eureka Moment",
            "Excavation Explosion", "Expansion // Explosion", "Expose to Daylight", "Failed Inspection", "Faithful Mending",
            "Failed Fording", "Faithless Salvaging", "Fall of the Gavel", "Fallaji Excavation", "Fanatical Offering", "Fateful End",
            "Fell the Pheasant", "Ferocious Charge", "Foresee", "Foul Play", "Frantic Inventory", "Frantic Search",
            "Funeral Rites", "Fungal Infection", "Furious Bellow", "Geist Snatch", "Get the Point", "Gild",
            "Glittering Wish", "Golden Wish",             "Giant's Ire", "Glimmerburst", "Grand Crescendo", "Grapple with Death", "Grim Bounty", "Grisly Ritual", "Growth Spiral",
            "Hamato Guardian Stance", "He's Dead, Jim", "Hire a Crew", "Honor the God-Pharaoh", "Hornswoggle", "Hour of Defeat", "Imperial Oath", "Imperial Seal",
            "Improvised Weaponry", "Infernal Contract", "Infernal Grasp", "Inordinate Rage", "Integrity // Intervention", "Introduction to Prophecy",
            "Invoke the Divine", "Jaya's Firenado", "Jaya's Greeting", "Joust Through", "Kindled Heroism",
            "Kiss of Death", "Last Kiss", "Launch Mishap", "Lessons from Life", "Lich's Caress",
            "Living Wish",             "Lightning Helix", "Lightning Javelin", "Lose Hope", "Lucky Offering", "Magma Jet", "Magma Opus",
            "Maw of the Mire", "Memory Drain", "Merciful Mandate", "Moment of Craving", "Moment of Triumph", "Morbid Hunger",
            "Narrow Escape", "Natural End", "Night's Whisper", "Offering to Asha", "On the Job", "Overrule", "Pharika's Cure",
            "Peppersmoke", "Piercing Light", "Pile On", "Pirate's Pillage", "Pirate's Prize", "Plunge into Winter", "Pointed Discussion",
            "Poison Arrow", "Pore Over the Pages", "Preordain", "Quarrel's End", "Rabbit Response", "Ray of Dissolution", "Read the Bones",
            "Reckless Ransacking", "Reckless Spite", "Refute", "Release the Gremlins", "Rewind", "Rhonas's Last Stand", "Rise of Eagles",
            "Rise of the Ants", "Risky Research", "Risky Shortcut", "Romantic Rendezvous", "Rootgrapple", "Rubble Reading", "Sacred Fire",
            "Sage's Dousing", "Salt Road Skirmish", "Sami's Curiosity", "Samut's Sprint", "Sanctify", "Savor", "Scour All Possibilities",
            "Behold the Beyond", "Grim Tutor", "Green Sun's Zenith", "Seize the Spoils", "Select for Inspection", "Sephiroth's Intervention", "Serum Visions", "Sign in Blood", "Snakeskin Veil",
            "Shelob's Ambush", "Silverstrike", "Skullcrack", "Skywhaler's Shot", "Smiting Helix", "Solemn Offering",
            "Sorin's Thirst", "Sorin's Vengeance", "Soul Feast", "Sovereign's Bite", "Spark Jolt",
            "Spectral Reserves", "Spoils of Adventure", "Springsage Ritual", "Stand Firm", "Stern Lesson", "Stolen Grain", "Strength of Arms",
            "Storm Strike", "Stymied Hopes", "Succumb to Temptation", "Summoner's Bane", "Survey the Wreckage", "Surge of Thoughtweft", "Swell of Growth",
            "Syphon Essence", "Syphon Fuel", "Take Inventory", "Taken by Nightmares", "Tamiyo's Epiphany", "Take Up the Shield", "Tamiyo's Safekeeping", "Taste of Blood", "Tel-Jilad Justice",
            "Temporal Machinations", "Tendrils of Agony", "The Art of Tea", "The Chase Is On", "The Crystal's Chosen", "They Went This Way", "Thoughtweft Gambit", "Time Wipe",
            "Titan's Strength", "Triumphant Surge", "Ulcerate", "Unauthorized Exit", "Unexpected Windfall", "United Front",
            "Unsubtle Mockery", "Unwind", "Vampire's Kiss", "Vampiric Feast", "Vampiric Touch", "Vampiric Tutor",
            "Vanquish the Foul", "Venom's Hunger", "Vicious Hunger", "Violet Pall", "Visions of Villainy", "Void Helix", "Voyage Home",
            "Voyage's End", "Vraska's Contempt", "Warleader's Helix", "Wicked Pact", "Winds of Rebuke",
            "Winter's Intervention", "Withering Torment", "Your Fate Ends Here"];

        var permanentRiders = GeneratedCardInventory.Entries
            .Where(entry => entry.Declaration.Faces[0].Spell is { Effect: EffectDef.Instructions }
                && CardImplementation.IsPlayable(entry.Name, out _)
                && PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(entry.Name)!)
                    .Any(line => ReadPermanentRiderSpell(line.Text) is not null))
            .Select(entry => entry.Name);
        expected = [.. expected, .. permanentRiders];

        var quotedBatches = GeneratedCardInventory.Entries
            .Where(entry => entry.Declaration.Faces[0].Spell is { Effect: EffectDef.Instructions steps } spell
                && !SpellParagraphs.IsComposed(spell)
                && steps.Steps.Any(step => step is EffectDef.CreateCreatureTokens { Abilities.Count: > 0 })
                && CardImplementation.IsPlayable(entry.Name, out _))
            .Select(entry => entry.Name);

        var conditionalDiscards = GeneratedCardInventory.Names.Where(name =>
            ConditionalStepInAGameTests.DrawsBeforeAnArtifactCheck(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText) > 0);
        var generatedJoinedParagraphs = GeneratedCardInventory.Entries.Where(entry =>
            entry.Declaration.Faces.Any(face => face.Spell is { Effect: EffectDef.Instructions } spell && !SpellParagraphs.IsComposed(spell))
            && CardImplementation.IsPlayable(entry.Name, out _))
            .Select(entry => EmbeddedCardRepository.Shared.GetByName(entry.Name)!)
            .Where(card => PrintedLines.Of(card).Any(line => Family.Read(card, line) is not null))
            .Select(card => card.Name);
        var borrowThenCast = SpellParagraphsInAGameTests.Composed.Where(SpellParagraphsInAGameTests.BorrowsThenCastsFromHand);
        Family.PlayedCards().Should().BeEquivalentTo(expected.Union(quotedBatches).Union(conditionalDiscards)
            .Union(generatedJoinedParagraphs).Union(borrowThenCast));
    }

    [GeneratedRegex(@"^(?<you>you )?(?:draw (?<d>a|two|three|four) cards?|(?<v>gain|lose) (?<n>\d+) life)$|^(?<t>target (?:player|opponent)|each player|each opponent) loses (?<l>\d) life$|^(?<em>each player mills) two cards$"
        + @"|^target player draws (?<td>a|two|three|four) cards?$|^loses (?<ls>\d+) life$|^[a-z][a-z \x27]*? deals (?<drain>\d+) damage to each opponent$"
        + @"|^(?<k>discard|mill) (?<x>a|two|three) cards?$|^(?<k>scry|surveil) (?<x>\d)$|^(?<i>investigate)$|^(?<hand>you may put a land card from your hand onto the battlefield)(?<tapped> tapped)?$|^put (?<back>a|two) cards? from your hand on top of your library(?: in any order)?$|^(?<u>untap) up to (?<un>two|three|four) lands$"
        + @"|^(?:you )?create (?<q>a|two|three|four) (?:tapped )?(?:\d+/\d+ (?:white|blue|black|red|green|colorless) )?(?<token>[a-z' ]+?)(?: (?:artifact |enchantment )?creature)? tokens?(?: with [a-z]+)?$")]
    private static partial Regex Clause();

    private static bool IsLiveLandHold(string words) => words == "lands you control don't untap during your next untap step";

    private static BoardSpellGame.Board? LiveHoldBoard(TestGame game, string printed) =>
        Clauses(printed).Any(IsLiveLandHold) ? LiveUntapHoldSpellGame.ArrangeLands(game, [game.Alice]) : null;

    private static async Task CheckLiveHold(BoardSpellGame.Board? board)
    {
        if (board is null) return;
        await board.Then();
        Assert.Equal(board.Expected, board.Observe());
    }

    internal static async Task PlayJoinedBoard(string name, JoinedBoardLine joined, int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        game.SetTurn(you);
        ICard? spell = null;
        var scene = await joined.Arrange(game, you, () => spell);
        ScenarioKit.SupplyPrintedCastCosts(game, you, printed);
        scene.Queue();
        spell = await ScenarioKit.Cast(game, you, name, SpellLines.Mana(printed.ManaCost));
        await game.ResolveAsync();
        scene.Check();
    }

    private const string SearchInvestigate =
        "Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Investigate.";

    private static async Task SearchThenInvestigate(string name, int seats, SpellDef? parsed = null)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var land = game.Place(you, "Forest", ZoneType.Library);
        game.Script(you).QueueLibraryPick(cards => cards.Single(card => card == land));
        var sequence = new List<string>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(evt =>
        {
            if (evt.Player == you) sequence.Add("shuffle");
        });
        game.Services.EventBus.Subscribe<KeywordActionEvent>(evt =>
        {
            if (evt.Action == KeywordActionFamilies.Investigate && evt.Player == you)
                sequence.Add(land is Permanent { IsTapped: true, Zone: ZoneType.Battlefield } ? "investigate" : "early");
        });

        if (parsed is null)
            await ScenarioKit.Cast(game, you, name, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        else
        {
            var fixture = game.Place(you, DefinitionBuild.Build(
                CardDefinition.Sorcery("Search fixture", "{0}").WithSpell(parsed).Build(), you), ZoneType.Hand);
            Assert.True(await game.CastAsync(you, fixture));
        }
        await game.ResolveAsync();

        Assert.Equal(new[] { "shuffle", "investigate" }, sequence);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
    }

    private static int Count(string word) => word switch { "a" => 1, "two" => 2, "three" => 3, "four" => 4, _ => int.Parse(word) };

    private const string NamedDrawPrefix = "draw cards equal to the number of cards named ";
    private const string NamedDrawAll = " in all graveyards";
    private const string NamedDrawYours = " in your graveyard";

    private static (string Name, bool All)? NamedDraw(string words)
    {
        if (!words.StartsWith(NamedDrawPrefix, StringComparison.Ordinal)) return null;
        if (words.EndsWith(NamedDrawAll, StringComparison.Ordinal))
            return (words[NamedDrawPrefix.Length..^NamedDrawAll.Length], true);
        return words.EndsWith(NamedDrawYours, StringComparison.Ordinal)
            ? (words[NamedDrawPrefix.Length..^NamedDrawYours.Length], false) : null;
    }

    private const string Venture = "venture into the dungeon";
    private const string TakeInitiative = "you take the initiative";

    private static bool HasDungeonStep(string printed) => Clauses(printed).Any(words => words is Venture or TakeInitiative);

    // What the printed words say happens to whom, in order: a card drawn, discarded or milled, a library looked at, a token
    // created, a change of a life total, or turns scheduled to be skipped.
    private static List<string> Expected(string printed, TestGame game, int? namedDraws = null)
    {
        var (caster, target) = (game.Alice, game.Bob);
        var events = new List<string>();
        if (IsPaidCounter(printed)) printed = printed.Replace("gain X life", $"gain {TaxX} life", StringComparison.Ordinal);
        foreach (var words in Clauses(printed))
        {
            if (SkipTurnsEffectGame.Count(words) is > 0 and var skips)
            {
                events.Add($"skip {caster.Name} {skips}");
                continue;
            }
            if (words is Venture or TakeInitiative)
            {
                events.Add($"{words} {caster.Name}");
                continue;
            }
            if (IsTopSearch(words))
            {
                events.Add($"shuffle {caster.Name} Swamp");
                continue;
            }
            if (IsLiveLandHold(words) || ObjectClause(words, game, events)) continue;
            // CR 701.6a: countering is none of these events; the games read it from the spell offered.
            if (words.StartsWith("counter target ", StringComparison.OrdinalIgnoreCase)) continue;
            if (CountedWords.Of(words) is { } counted && counted.Does(1).YourLife > 0)
            {
                var gain = counted.Does(counted.Count(game, caster)).YourLife;
                if (gain > 0) events.Add($"life {caster.Name} +{gain}");
                continue;
            }
            if (NamedDraw(words) is not null && namedDraws is { } count)
            {
                events.AddRange(Enumerable.Repeat($"draw {caster.Name}", count));
                continue;
            }
            var clause = Clause().Match(words);
            clause.Success.Should().BeTrue("\"{0}\" is a clause these games play in \"{1}\"", words, printed);
            string Group(string name) => clause.Groups[name].Value;
            if (clause.Groups["d"].Success)
                events.AddRange(Enumerable.Repeat($"draw {caster.Name}", Count(Group("d"))));
            else if (clause.Groups["t"].Success)
            {
                IEnumerable<Player> recipients = Group("t") switch
                {
                    "each player" => game.Players,
                    "each opponent" => game.Players.Skip(1),
                    _ => [target],
                };
                events.AddRange(recipients.Select(player => $"life {player.Name} -{Group("l")}"));
            }
            else if (clause.Groups["td"].Success)
                events.AddRange(Enumerable.Repeat($"draw {target.Name}", Count(Group("td"))));
            // A second verb keeps the subject of the first: the target player.
            else if (clause.Groups["ls"].Success)
                events.Add($"life {target.Name} -{Group("ls")}");
            // CR 120.4, 120.3a: every opponent is dealt the damage at once, then each loses that life.
            else if (clause.Groups["drain"].Success)
                events.AddRange(game.Players.Skip(1).Select(player => $"damage {player.Name} {Group("drain")}")
                    .Concat(game.Players.Skip(1).Select(player => $"life {player.Name} -{Group("drain")}")));
            else if (clause.Groups["em"].Success)
                events.AddRange(game.Players.SelectMany(player => Enumerable.Repeat($"mill {player.Name}", 2)));
            else if (Group("k") is "discard" or "mill")
                events.AddRange(Enumerable.Repeat($"{Group("k")} {caster.Name}", Count(Group("x"))));
            else if (Group("k") is "scry" or "surveil")
                events.Add($"{Group("k")} {caster.Name} {Count(Group("x"))}");
            else if (clause.Groups["u"].Success)
                events.AddRange(Enumerable.Repeat($"untap {caster.Name}", Count(Group("un"))));
            else if (clause.Groups["back"].Success)
                events.AddRange(Enumerable.Repeat($"back {caster.Name}", Count(Group("back"))));
            else if (clause.Groups["hand"].Success)
                events.Add($"enter {caster.Name} forest{(clause.Groups["tapped"].Success ? " tapped" : "")}");
            else if (clause.Groups["i"].Success)
                events.Add($"token {caster.Name} clue");
            else if (clause.Groups["q"].Success)
                events.AddRange(Enumerable.Repeat($"token {caster.Name} {Group("token")}", Count(Group("q"))));
            else
                events.Add($"life {caster.Name} {(Group("v") == "gain" ? "+" : "-")}{Group("n")}");
        }

        events.AddRange(Deaths(game, printed));
        events.AddRange(Shrunk(game, printed));
        return events;
    }

    private static bool Targets(string name) => Family.LinesOf(name)[0].Text.StartsWith("Target", StringComparison.Ordinal);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_DoesItsInstructionsInThePrintedOrder(string name)
    {
        var printed = Family.LinesOf(name)[0].Text;
        if (OptionalCastPriceInAGameTests.IsBargain(name))
        {
            foreach (var seats in new[] { 2, 4 }) await LinkedCastInAGameTests.PlayBargain(name, seats);
            return;
        }
        if (SwitchPowerAndToughnessInAGameTests.IsSwitchThenDraw(printed))
        {
            foreach (var seats in new[] { 2, 4 })
                await SwitchPowerAndToughnessInAGameTests.PlaySwitchThenDraw(name, seats, losesTarget: false);
            return;
        }
        if (printed == CountedTapThenScry)
        {
            foreach (var seats in new[] { 2, 4 })
            foreach (var x in new[] { 0, 2 })
                await TapBeforeScry(name, seats, x);
            return;
        }
        if (LibraryTutorInAGameTests.ReadsJoined(printed))
        {
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            foreach (var seats in new[] { 2, 4 }) await LibraryTutorInAGameTests.PlayJoined(card, printed, seats);
            return;
        }
        if (CountedTokenStepsGame.Read(printed) is { } tokens)
        {
            foreach (var seats in new[] { 2, 4 }) await tokens.Play(name, seats);
            return;
        }
        if (SpellParagraphsInAGameTests.BorrowsThenCastsFromHand(name))
        {
            await SpellParagraphsInAGameTests.PlayBorrowThenCast(name, 2);
            await SpellParagraphsInAGameTests.PlayBorrowThenCast(name, 4);
            return;
        }
        if (ControlSpellGame.Read(printed) is { } control)
        {
            await control.Play(name, 2);
            await control.Play(name, 4);
            return;
        }
        if (GiveGroupControlInAGameTests.OrderedGame(name, printed) is { } groupControl)
        {
            foreach (var seats in new[] { 2, 4 }) await groupControl(seats);
            return;
        }
        if (JoinedInstructionObservation.Read(printed) is { Discards: true } discard)
        {
            foreach (var seats in new[] { 2, 4 }) await OrderedDiscardSpellGame.Play(name, discard, seats);
            return;
        }
        if (SacrificeThen().Match(printed) is { Success: true } sacrifice)
        {
            foreach (var seats in new[] { 2, 4 }) await SacrificesThenDoes(name, sacrifice, seats);
            return;
        }
        if (printed.Contains("The Ring tempts you.", StringComparison.Ordinal))
        {
            foreach (var seats in new[] { 2, 4 }) await TemptAsTheLastStep(name, seats);
            return;
        }
        if (MakesARoleOrAnIncubator(printed))
        {
            await RoleAndIncubateInstructionInAGameTests.PlaySpell(name, Table.MinimumSeats);
            return;
        }
        if (JoinedTurnDamageGame.Read(printed) is { } prevention)
        {
            foreach (var seats in new[] { 2, 4 })
            {
                using var game = NewGame(seats);
                game.AddMana(game.Alice, Mana);
                var spell = game.Place(game.Alice, name, ZoneType.Hand);
                await prevention.Play(game, target => game.CastAsync(game.Alice, spell, target is null ? [] : [target]));
            }
            return;
        }
        if (CardsByNameInAGameTests.ReadsNamedDraw(printed))
        {
            await CardsByNameInAGameTests.PlayNamedDraw(name, printed, Table.MinimumSeats);
            return;
        }
        if (TopTakeObserver.Match(printed) is { Success: true, Index: 0 } look)
        {
            foreach (var seats in new[] { 2, 4 }) await TopTakeGame.PlayJoined(name, printed, look, seats);
            return;
        }
        if (printed.Contains("Bolster ", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var seats in new[] { 2, 4 }) await PlayBolsterSteps(name, printed, seats);
            return;
        }
        if (LosesXBeforeCreatingTappedArtifacts(printed))
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            foreach (var seats in new[] { 2, 4 }) await PlayArtifactCountedXSteps(row, printed, seats);
            return;
        }
        if (LookAssignmentsObserver.Reads(printed))
        {
            foreach (var seats in new[] { 2, 4 }) await LookAssignmentsSpellGame.PlayJoined(name, printed, seats);
            return;
        }
        if (EarlierCreature().Match(printed) is { Success: true } earlier)
        {
            foreach (var seats in new[] { 2, 4 }) await GrantsToEarlierCreature(name, seats, earlier);
            return;
        }
        if (ReturnsCardsThenExilesItself(Family.LinesOf(name)[0].Text))
        {
            foreach (var seats in new[] { 2, 4 })
                await ReturnTwoThenExile(seats, game => (Card)game.Place(game.Alice, name, ZoneType.Hand),
                    announceX: Family.LinesOf(name)[0].Text.StartsWith("Return X ", StringComparison.Ordinal));
            return;
        }
        if (OptionalCreatureBoost().Match(printed) is { Success: true } optionalBoost)
        {
            foreach (var seats in new[] { 2, 4 }) await BoostsAndFinishesWithAnyLegalTarget(name, seats, optionalBoost);
            return;
        }
        if (ConditionalDrawAfterChange().Match(printed) is { Success: true } conditionalDraw)
        {
            foreach (var seats in new[] { 2, 4 }) await ChangesThenChecksForDraw(name, seats, conditionalDraw);
            return;
        }
        if (ArtifactSweep().IsMatch(printed))
        {
            foreach (var seats in new[] { 2, 4 }) await CountsTheArtifactsItDestroyed(name, seats);
            return;
        }
        if (GroupDamageAmongSteps().Match(printed) is { Success: true } groupDamage)
        {
            foreach (var seats in new[] { 2, 4 }) await DealsGroupDamageAmongItsSteps(name, seats, groupDamage);
            return;
        }
        if (SweepThenScry().Match(printed) is { Success: true } sweep)
        {
            foreach (var seats in new[] { 2, 4 }) await ShrinksTheTableBeforeScrying(name, seats, sweep);
            return;
        }
        if (printed.Split(". ", 2) is [var exile, var remainder] && exile.StartsWith("Exile target ", StringComparison.Ordinal)
            && exile.EndsWith("card from a graveyard", StringComparison.Ordinal)
            && (remainder.StartsWith("Create ", StringComparison.Ordinal) || remainder == "Draw a card."))
        {
            foreach (var seats in new[] { 2, 4 }) await ExileBeforeIndependentSteps(name, seats, remainder);
            return;
        }
        if (Family.LinesOf(name)[0].Text.StartsWith("Players can't gain life this turn. Damage can't be prevented this turn.", StringComparison.Ordinal))
        {
            foreach (var seats in new[] { 2, 4 })
                if (name == "Call In a Professional")
                    await new DamageHInAGameTests().TheActualSpellGetsThroughWithoutSpendingFinitePrevention(name, seats, "2R", 3, true);
                else await TurnProhibitionsInAGameTests.PlayDamageSpell(name, seats, bounce: false);
            return;
        }
        if (TurnProhibitionWithOptionalHit(printed))
        {
            foreach (var seats in new[] { 2, 4 })
                await PlayTurnProhibitionWithOptionalHit(seats, game => game.Place(game.Alice, name, ZoneType.Hand), "R");
            return;
        }
        if (SelfDamageSpellAndDamageWatcherGames.Plays(printed) is { Success: true } selfDamage)
        {
            foreach (var seats in new[] { 2, 4 }) await SelfDamageSpellAndDamageWatcherGames.Play(name, selfDamage, seats);
            return;
        }
        if (DungeonRulesInAGameTests.HasSpellRider(printed))
        {
            foreach (var seats in new[] { 2, 4 }) await DungeonRulesInAGameTests.PlaySpellRider(name, printed, seats);
            return;
        }
        if (WishStepsInAGameTests.Plays(Family.LinesOf(name)[0].Text))
        {
            foreach (var seats in new[] { 2, 4 }) await WishStepsInAGameTests.Play(name, seats);
            return;
        }
        if (ContainsConditionalStep(Family.LinesOf(name)[0].Text))
        {
            foreach (var seats in new[] { 2, 4 }) await ConditionalStepInAGameTests.PlayConditionalSpell(name, seats);
            return;
        }
        if (Family.LinesOf(name)[0].Reading.Rest is { } half)
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            if (row.Layout == "adventure" && half == "Stomp")
            {
                foreach (var seats in new[] { 2, 4 })
                    await new CantBePreventedInAGameTests().Stomp_ThroughAShield_DealsTwoDamage(seats);
                return;
            }
            var line = PrintedLines.Of(row).FirstOrDefault(line =>
                line.Face == half && (DestroysNonbasicThenDealsDamage(line.Text) || UntapsAfterGranting(line.Text)));
            foreach (var seats in new[] { 2, 4 })
                if (line is not null)
                    await PlaySplitLine(row, line, seats);
                else if (name == OrdinarySplitSpellsInAGameTests.Integrity)
                    await new OrdinarySplitSpellsInAGameTests().IntegrityAndInterventionUseTheRedSpellReductionAndResolveTheirOwnClause(seats, right: true);
                else await OrdinarySplitSpellsInAGameTests.PlayDamageAndDraw(name, half, seats);
            return;
        }
        if (DividedSpellStepsInAGameTests.ReadsDivision(Family.LinesOf(name)[0].Text))
        {
            foreach (var seats in new[] { 2, 4 }) await DividedSpellStepsInAGameTests.PlayWholeSpell(name, seats);
            return;
        }
        if (AnnouncedXHandCast(Family.LinesOf(name)[0].Text))
        {
            foreach (var seats in new[] { 2, 4 }) await AnnouncedXHandCastInAGameTests.PlayWholeCard(name, seats);
            return;
        }
        // A search and then the spell into its owner's library (CR 701.24c): its X is announced as it is cast.
        if (BoundedSearchInAGameTests.SearchesThenShufflesItselfIn(Family.LinesOf(name)[0].Text))
        {
            foreach (var seats in new[] { 2, 4 }) await BoundedSearchInAGameTests.PlaySearchThenShuffleItselfIn(name, seats);
            return;
        }
        if (AnnouncedTokenBatchesInAGameTests.PlaysJoined(name))
        {
            foreach (var seats in new[] { 2, 4 }) await AnnouncedTokenBatchesInAGameTests.PlayJoined(name, seats);
            return;
        }

        if (JoinedDeclarationGame.Reads(printed))
        {
            foreach (var seats in new[] { 2, 4 }) await JoinedDeclarationGame.Play(name, printed, seats);
            return;
        }

        if (ReadPermanentRiderSpell(printed) is { } permanent)
        {
            foreach (var seats in new[] { 2, 4 })
            {
                if (SpellParagraphsInAGameTests.Composes(name))
                    await new SpellParagraphsInAGameTests().EveryPrintedLineHasItsEffect_InPrintedOrder(name, seats);
                else await PlayPermanentRider(name, permanent.Rider, seats, permanent.Scry);
            }
            return;
        }

        if (TimedTopPlaySpellSteps.ReturnsThenExiles(printed))
        {
            foreach (var seats in new[] { 2, 4 })
                foreach (var (choose, remove) in new[] { (true, false), (true, true), (false, false) })
                {
                    using var game = NewGame(seats);
                    var card = game.Place(game.Alice, name, ZoneType.Hand);
                    game.AddMana(game.Alice, Mana);
                    await TimedTopPlaySpellSteps.ReturnAndExile(game, card, choose, remove);
                }
            return;
        }

        if (TimedTopPlaySpellSteps.PumpsThenExiles(printed))
        {
            foreach (var seats in new[] { 2, 4 })
                foreach (var remove in new[] { false, true })
                {
                    using var game = NewGame(seats);
                    var card = game.Place(game.Alice, name, ZoneType.Hand);
                    game.AddMana(game.Alice, Mana);
                    await TimedTopPlaySpellSteps.PumpAndExile(game, card, remove);
                }
            return;
        }

        if (printed == SearchInvestigate)
        {
            foreach (var seats in new[] { 2, 4 }) await SearchThenInvestigate(name, seats);
            return;
        }
        if (TopOrderJoinedSpells.Reads(printed))
        {
            foreach (var seats in new[] { 2, 4 }) await TopOrderJoinedSpells.Play(name, printed, seats);
            return;
        }
        if (JoinedBoardLine.ReadSpell(printed, name) is { } joined)
        {
            foreach (var seats in new[] { 2, 4 }) await PlayJoinedBoard(name, joined, seats);
            return;
        }

        foreach (var seats in new[] { 2, 4 })
        {
            using var game = NewGame(seats);
            var text = printed;
            var untap = LiveHoldBoard(game, text);
            var topSearch = IsTopSearch(text);
            if (topSearch) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            var events = Watch(game, text);
            WatchTopSearch(game, text, events);
            var damage = game.Record<DamageDealtEvent>();
            var countered = game.Record<SpellCounteredEvent>();
            var card = await Cast(game, name, Targets(name) ? game.Bob : null);
            AssertTargetsOffered(game, text);
            // What a cost did is no part of the line.
            events.Clear();
            var investigations = game.Record<KeywordActionEvent>();
            await game.ResolveAsync();
            // CR 701.16a: the Clue is made by investigating, which other abilities look for.
            investigations.Count(e => string.Equals(e.Action, "investigate", StringComparison.OrdinalIgnoreCase))
                .Should().Be(Clauses(text).Count(words => words == "investigate"), text);

            var delayed = DelayedTokenStep(text);
            events.Should().Equal(Expected(delayed?.Immediate ?? text, game), "{0}: {1}", name, text);
            if (delayed is { } creation)
            {
                var firing = Assert.Single(ExileCreatedTokensEffectGame.Waiting(game, game.Alice));
                ExileCreatedTokensEffectGame.CheckTiming(firing, creation.Words);
                var entrants = firing.About.StillThere.Cast<Permanent>().ToArray();
                ExileCreatedTokensEffectGame.CheckBatch(game.Alice, creation.Words, creation.Token, entrants, creation.Token.Count);
                await ExileCreatedTokensEffectGame.Finish(game, game.Alice, creation.Words);
            }
            if (!text.Contains(" damage ", StringComparison.Ordinal))
                damage.Should().BeEmpty("a life loss is not damage (CR 120.3)");
            var destination = topSearch ? ZoneType.Exile
                : ReboundKeywordProofTests.HandCastDestination(EmbeddedCardRepository.Shared.GetByName(name)!);
            card.Zone.Should().Be(destination);
            countered.Should().HaveCount(text.StartsWith("Counter target ", StringComparison.Ordinal) ? 1 : 0, text);
            AssertChanges(game, text);
            if (delayed is null) AssertCreatureTokens(game, text);
            await CheckLiveHold(untap);
        }
    }

    private static bool MakesARoleOrAnIncubator(string printed) =>
        printed.Contains(" Role token attached to ", StringComparison.Ordinal)
        || printed.EndsWith(". Incubate 3.", StringComparison.Ordinal);

    private static (string Immediate, string Words, TriggeredCreatureToken Token)? DelayedTokenStep(string printed)
    {
        var join = printed.IndexOf(". Create ", StringComparison.Ordinal);
        if (join < 0) return null;
        var start = join + 2;
        var words = SliceInfo.Lower(printed.TrimEnd('.')[start..]);
        if (ExileCreatedTokensEffectGame.TokenOf(words) is not { } token) return null;
        return (printed[..(start + words.IndexOf(". ", StringComparison.Ordinal))], words, token);
    }

    private static bool ContainsConditionalStep(string text) => text.Contains(". If you control ", StringComparison.Ordinal)
        || text.Contains(". Then if you control ", StringComparison.Ordinal);

    private static bool IsPaidCounter(string line) => line.StartsWith("Counter target ", StringComparison.Ordinal)
        && line.Contains(" unless its controller pays ", StringComparison.Ordinal);

    // Every such line of the pool, those of cards that are not playable yet for another line included.
    [Fact]
    public async Task EveryPoolLineOfTheFamily_DoesItsInstructionsInThePrintedOrder()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(card => card.Lines.Where(line => Family.Read(card.Card, line) is not null)
                .Select(line => (card.Card, Line: line, Split: line.Face is not null
                    && NamedCardFactory.DeclaredDefinitionOf(card.Card.Name) is { HasSplitSpellFaces: true },
                    Rider: ReadPermanentRiderSpell(line.Text))))
            // Whole-card games arrange objects. Play released halves here as well, using their own targets and cost.
            .Where(entry => entry.Split || entry.Rider is { Scry: not null }
                || !ActsOnAnObject(entry.Line.Text) && !ContainsConditionalStep(entry.Line.Text)
                || AnnouncedTokenBatchesInAGameTests.PlaysJoined(entry.Card.Name))
            .Where(entry => ControlSpellGame.Read(entry.Line.Text) is null)
            // These need cards outside the game or the card's own name: the whole-card games play them.
            .Where(entry => !WishStepsInAGameTests.Plays(entry.Line.Text)
                && entry.Rider is null or { Scry: not null })
            .DistinctBy(entry => entry.Line.RecordText, StringComparer.Ordinal).ToList();
        var text = lines.Select(entry => entry.Line.Text);
        text.Should().Contain(line => line.Contains("Each opponent loses")).And.Contain(line => line.StartsWith("Target opponent"))
            .And.Contain(line => line.StartsWith("You gain"));
        lines.Should().Contain(entry => entry.Split && entry.Line.Face == "Explosion")
            .And.Contain(entry => entry.Split && entry.Line.Face == "Intervention");
        foreach (var (row, printed, split, rider) in lines)
            foreach (var seats in new[] { 2, 4 })
            {
                if (GiveGroupControlInAGameTests.OrderedGame(row.Name, printed.Text) is { } groupControl)
                {
                    await groupControl(seats);
                    continue;
                }
                if (JoinedInstructionObservation.Read(printed.Text) is { Discards: true } discard)
                {
                    var spell = Assert.IsType<SpellDef>(Family.DefineSpell(Family.Read(row, printed)!));
                    await OrderedDiscardSpellGame.Play(row.Name, discard, seats, spell);
                    continue;
                }
                if (printed.Text == CountedTapThenScry)
                {
                    foreach (var x in new[] { 0, 2 }) await TapBeforeScry(row.Name, seats, x);
                    continue;
                }
                if (SacrificeThen().Match(printed.Text) is { Success: true } sacrifice)
                {
                    // A card still refused for another line is played from these words.
                    await SacrificesThenDoes(row.Name, sacrifice, seats,
                        CardImplementation.IsPlayable(row.Name, out _) ? null : game => PrintedInstructionFixture(game, row, printed));
                    continue;
                }
                // Each such line names its own targets and checks its own tokens, so it is played by its card's name.
                if (MakesARoleOrAnIncubator(printed.Text))
                {
                    await RoleAndIncubateInstructionInAGameTests.PlaySpell(row.Name, seats);
                    continue;
                }
                if (ArtifactSweep().IsMatch(printed.Text))
                {
                    await CountsTheArtifactsItDestroyed(row.Name, seats);
                    continue;
                }
                // A sweep among other sentences needs a board; a bare drain is played from the printed words below.
                if (GroupDamageAmongSteps().Match(printed.Text) is { Success: true } sweep && !sweep.Groups["opponents"].Success)
                {
                    await DealsGroupDamageAmongItsSteps(row.Name, seats, sweep);
                    continue;
                }
                if (TopTakeObserver.Match(printed.Text) is { Success: true, Index: 0 } look)
                {
                    await TopTakeGame.PlayJoined(row.Name, printed.Text, look, seats);
                    continue;
                }
                if (printed.Text.Contains("Bolster ", StringComparison.OrdinalIgnoreCase))
                {
                    await PlayBolsterSteps(row.Name, printed.Text, seats);
                    continue;
                }
                if (LosesXBeforeCreatingTappedArtifacts(printed.Text))
                {
                    await PlayArtifactCountedXSteps(row, printed.Text, seats);
                    continue;
                }
                if (TopOrderJoinedSpells.Reads(printed.Text))
                {
                    await TopOrderJoinedSpells.Play(row.Name, printed.Text, seats);
                    continue;
                }
                if (LookAssignmentsObserver.Reads(printed.Text))
                {
                    await LookAssignmentsSpellGame.PlayJoined(row.Name, printed.Text, seats);
                    continue;
                }
                if (printed.Text.EndsWith("The Ring tempts you.", StringComparison.Ordinal))
                {
                    await TemptAsTheLastStep(row.Name, seats);
                    continue;
                }
                if (DungeonRulesInAGameTests.HasSpellRider(printed.Text))
                {
                    await DungeonRulesInAGameTests.PlaySpellRider(row.Name, printed.Text, seats);
                    continue;
                }
                if (split)
                {
                    await PlaySplitLine(row, printed, seats);
                    continue;
                }
                if (rider is { Scry: not null } permanent)
                {
                    await PlayPermanentRider(row.Name, permanent.Rider, seats, permanent.Scry);
                    continue;
                }
                if (BoundedSearchInAGameTests.SearchesThenShufflesItselfIn(printed.Text))
                {
                    await BoundedSearchInAGameTests.PlaySearchThenShuffleItselfIn(row.Name, seats);
                    continue;
                }
                if (LibraryTutorInAGameTests.ReadsJoined(printed.Text))
                {
                    var parsed = Assert.IsType<SpellDef>(Family.DefineSpell(Family.Read(row, printed)!));
                    await LibraryTutorInAGameTests.PlayJoined(row, printed.Text, seats, parsed);
                    continue;
                }
                if (printed.Text == SearchInvestigate)
                {
                    var parsed = Assert.IsType<SpellDef>(Family.DefineSpell(Family.Read(row, printed)!));
                    await SearchThenInvestigate(row.Name, seats, parsed);
                    continue;
                }
                if (ReturnsCardsThenExilesItself(printed.Text))
                {
                    await ReturnTwoThenExile(seats, game => PrintedInstructionFixture(game, row, printed, x: 2));
                    continue;
                }
                if (CountedTokenStepsGame.Read(printed.Text) is { } tokens)
                {
                    await tokens.Play(row.Name, seats);
                    continue;
                }
                if (AnnouncedTokenBatchesInAGameTests.PlaysJoined(row.Name))
                {
                    await AnnouncedTokenBatchesInAGameTests.PlayJoined(row.Name, seats);
                    continue;
                }

                if (TurnProhibitionWithOptionalHit(printed.Text))
                {
                    await PlayTurnProhibitionWithOptionalHit(seats, game => PrintedInstructionFixture(game, row, printed), "");
                    continue;
                }
                if (printed.Face == "Stomp" && row.Layout == "adventure")
                {
                    await new CantBePreventedInAGameTests().Stomp_ThroughAShield_DealsTwoDamage(seats);
                    continue;
                }
                using var game = NewGame(seats);
                var line = printed.Text;
                if (JoinedTurnDamageGame.Read(line) is { } prevention)
                {
                    var parsed = Assert.IsType<SpellDef>(Family.DefineSpell(Family.Read(row, printed)!));
                    await prevention.Play(game, parsed);
                    continue;
                }
                if (JoinedBoardLine.ReadSpell(line, row.Name) is { } board)
                {
                    var parsed = Assert.IsType<SpellDef>(Family.DefineSpell(Family.Read(row, printed)!));
                    var fixture = game.Place(game.Alice, DefinitionBuild.Build(
                        CardDefinition.Instant("Board fixture", "{0}").WithSpell(parsed).Build(), game.Alice), ZoneType.Hand);
                    var scene = await board.Arrange(game, game.Alice, () => fixture);
                    scene.Queue();
                    Assert.True(await game.CastAsync(game.Alice, fixture), line);
                    await game.ResolveAsync();
                    scene.Check();
                    continue;
                }
                if (TimedTopPlaySpellSteps.ReturnsThenExiles(line))
                {
                    await TimedTopPlaySpellSteps.ReturnAndExile(game, PrintedInstructionFixture(game, row, printed),
                        choose: true, remove: false);
                    continue;
                }
                if (TimedTopPlaySpellSteps.PumpsThenExiles(line))
                {
                    await TimedTopPlaySpellSteps.PumpAndExile(game, PrintedInstructionFixture(game, row, printed), remove: false);
                    continue;
                }
                var untap = LiveHoldBoard(game, line);
                var dungeon = HasDungeonStep(line);
                if (dungeon) DungeonGameBoard.Arrange(game);
                var namedDraw = Clauses(line).Select(NamedDraw).SingleOrDefault(draw => draw.HasValue);
                var card = namedDraw.HasValue ? PrintedInstructionFixture(game, row, printed, row.Name)
                    : IsPaidCounter(line) || dungeon ? PrintedInstructionFixture(game, row, printed)
                    : OrderedStepsSpellTimingTests.Built(game, char.ToLowerInvariant(line[0]) + line[1..].TrimEnd('.'));
                game.Place(game.Alice, "Plains", ZoneType.Hand);
                HoldALand(game, line);
                if (line.Contains("ntap up to", StringComparison.Ordinal)) TappedLands.Put(game, game.Alice, TappedLands.Count(line));
                KeepSurveilledCards(game, line);
                var countered = game.Record<SpellCounteredEvent>();
                var offered = CounterSpellGame.Offer(game, game.Alice, game.Bob, line);
                if (offered is not null)
                {
                    game.Script(game.Alice).QueueTargets([offered]);
                    if (IsPaidCounter(line)) game.Script(game.Bob).QueueYesNo(false);
                }
                else if (Clauses(line).Any(words => words.Contains("target ", StringComparison.Ordinal)))
                    game.Script(game.Alice).QueueTargets([game.Bob]);
                (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue(line);
                foreach (var words in Clauses(line))
                    if (CountedWords.Of(words) is { } amount && amount.Does(1).YourLife > 0)
                        amount.Arrange(game);
                int? namedDraws = null;
                if (namedDraw is { } counted)
                {
                    game.Place(game.Alice, row.Name, ZoneType.Graveyard);
                    game.Place(game.Bob, row.Name, ZoneType.Graveyard);
                    // The first draw does not change either graveyard. Count while the resolving spell is on the stack.
                    IEnumerable<Player> owners = counted.All ? game.Players : [game.Alice];
                    namedDraws = owners.Sum(player => player.Zones.Graveyard.CardsView.Count(card =>
                        card.Name.Equals(counted.Name, StringComparison.OrdinalIgnoreCase)));
                }
                var events = Watch(game, line);
                WatchTopSearch(game, line, events);
                await game.ResolveAsync();

                events.Should().Equal(Expected(line, game, namedDraws), line);
                countered.Select(e => e.CounteredSpell).Should().Equal(offered is null ? [] : new Majik.Core.Spells.ISpell[] { offered }, line);
                await CheckLiveHold(untap);
            }
    }

    private static bool TurnProhibitionWithOptionalHit(string line) =>
        line.StartsWith("Damage can't be prevented this turn. ", StringComparison.Ordinal)
        && line.EndsWith(" deals 3 damage to up to one target creature or planeswalker.", StringComparison.Ordinal);

    private static async Task PlayTurnProhibitionWithOptionalHit(int seats, Func<TestGame, Card> place, string mana)
    {
        // CR 115.6, 608.2b, 615.12. Choosing none is legal. Losing the chosen target stops the entire spell.
        foreach (var (choose, leaves) in new[] { (false, false), (true, false), (true, true) })
        {
            using var game = NewGame(seats);
            var target = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
            var other = (Permanent)game.Place(game.Bob, "Wall of Stone");
            var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            var shield = new FiniteDamageShield(target, 6);
            var otherShield = new FiniteDamageShield(other, 6);
            game.Services.Replacements.Register(shield);
            game.Services.Replacements.Register(otherShield);
            var spell = place(game);
            if (mana.Length > 0) game.AddMana(game.Alice, mana);
            game.Script(game.Alice).QueueTargets(choose ? [target] : []);
            Assert.True(await game.CastAsync(game.Alice, spell));
            if (leaves)
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Hand, game.Bob);
            await game.ResolveAsync();
            Assert.Equal(choose && !leaves ? 3 : 0, target.MarkedDamage);
            Assert.Equal(6, shield.RemainingPool);
            Assert.Equal(leaves ? 0 : 1, DamageFunnel.Deal(other, 1, attacker));
        }
    }

    private static bool ReturnsCardsThenExilesItself(string line) =>
        line.StartsWith("Return two target cards from your graveyard to your hand. Exile ", StringComparison.Ordinal)
        || line.StartsWith("Return X target cards from your graveyard to your hand. Exile ", StringComparison.Ordinal);

    private static async Task ReturnTwoThenExile(int seats, Func<TestGame, Card> place, bool announceX = false)
    {
        using var game = NewGame(seats);
        var caster = game.Alice;
        var first = game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(caster, "Lightning Bolt", ZoneType.Graveyard);
        var other = game.Place(caster, "Forest", ZoneType.Graveyard);
        var spell = place(game);
        game.AddMana(caster, Mana);
        if (announceX)
        {
            game.AddMana(caster, "CCCC");
            game.Script(caster).QueueX(2);
        }
        game.Script(caster).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(caster, spell));

        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        var watched = moves.Where(move => move.Card == first || move.Card == second || move.Card == spell)
            .Select(move => (move.Card.Name, move.ToZone)).ToArray();
        Assert.Equal(3, watched.Length);
        watched.Take(2).Should().BeEquivalentTo(new[] { (first.Name, ZoneType.Hand), (second.Name, ZoneType.Hand) });
        Assert.Equal((spell.Name, ZoneType.Exile), watched[2]);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    private static Card PrintedInstructionFixture(TestGame game, CardEntity row, PrintedLine printed,
        string name = "Payment Fixture", int x = TaxX)
    {
        var spell = Family.DefineSpell(Family.Read(row, printed)!)!;
        var cost = spell.ReadsAnnouncedX ? "{X}" : "{0}";
        var definition = CardDefinition.Instant(name, cost)
            .Spell(targets => { foreach (var target in spell.Targets) targets.Target(target); }, spell.Effect).Build();
        if (spell.ReadsAnnouncedX)
        {
            game.Script(game.Alice).QueueX(x);
            game.AddMana(game.Alice, new string('C', x));
        }
        return game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
    }

    private static async Task PlaySplitLine(CardEntity row, PrintedLine line, int seats)
    {
        if (DestroysNonbasicThenDealsDamage(line.Text))
        {
            await PlayDestroyLandAndDamage(row, line, seats);
            return;
        }
        if (UntapsAfterGranting(line.Text))
        {
            using var floor = TestGame.AtLeastSeats(seats);
            await FusedSplitSpellsInAGameTests.PlayWay(row.Name, Game.Offering.CastOptions.SplitLeftId);
            return;
        }
        var face = FaceCast.Printing(row, line);
        var spell = NamedCardFactory.DeclaredDefinitionOf(row.Name)!.Faces
            .Single(candidate => candidate.Printed.Name == face.Name).Spell!;
        if (spell.Effect is EffectDef.Instructions { ReadsAnnouncedX: true })
        {
            await OrdinarySplitSpellsInAGameTests.PlayDamageAndDraw(row.Name, face.Name, seats);
            return;
        }

        using var game = NewGame(seats);
        var card = game.Place(game.Alice, row.Name, ZoneType.Hand);
        ArrangeObjects(game, line.Text);
        game.AddMana(game.Alice, FaceCast.PoolMana(face.ManaCost));
        (await game.ActAsync(game.Alice, face.Cast(card))).Should().BeTrue("{0} casts independently", face.Name);
        var events = Watch(game, line.Text);
        await game.ResolveAsync();

        events.Should().Equal(Expected(line.Text, game), "{0}: {1}", row.Name, line.Text);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 121.4, 704.3, 704.5a, 704.5b: state-based actions wait for the whole spell, so the player loses once, after it.
    [Theory]
    [InlineData("Night's Whisper")]
    [InlineData("Ambition's Cost")]
    [InlineData("Ancient Craving")]
    [InlineData("Succumb to Temptation")]
    public async Task AnEmptyLibraryAndTheLifeLoss_LoseTheGameOnce_AfterTheWholeSpell(string name)
    {
        using var game = new TestGame(new TestSeat(Deck: []), new TestSeat(Deck: ["Plains"]));
        game.Alice.LoseLife(18);
        var events = Watch(game);
        var lost = game.Record<PlayerLostEvent>();
        await Cast(game, name, null);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().BeLessThanOrEqualTo(0);
        events.Should().ContainSingle().Which.Should().StartWith("life Alice -", "the loss happens though nothing is drawn");
        lost.Should().ContainSingle();
    }

    // CR 603.3, 704.3: a trigger on the draws waits, and the player loses to the life loss before it goes on the stack.
    [Fact]
    public async Task ATriggerOnTheDraws_DoesNotComeBetweenTheSteps()
    {
        using var game = NewGame();
        game.Place(game.Bob, "Underworld Dreams");
        game.Alice.LoseLife(18);
        var events = Watch(game);
        await Cast(game, "Night's Whisper", null);
        await game.ResolveAsync();

        events.Should().Equal("draw Alice", "draw Alice", "life Alice -2");
        game.Alice.HasLost.Should().BeTrue();
    }

    // CR 704.3: the life is gained before the player who lost the last of theirs leaves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADrainThatKills_StillGainsTheLife(int seats)
    {
        using var game = NewGame(seats);
        game.Bob.LoseLife(19);
        var events = Watch(game);
        await Cast(game, "Soul Feast", game.Bob);
        await game.ResolveAsync();

        events.Should().Equal("life Bob -4", "life Alice +4");
        game.Alice.LifeTotal.Should().Be(24);
        game.Bob.HasLost.Should().BeTrue();
    }

    // CR 119.7, 119.8, 101.2, 614.1a, 121.2: an instruction that is prevented or replaced leaves the others as printed
    // (CR 608.2c), and a replacement of one kind of event applies to that step only.
    [Theory]
    [InlineData("no gain", "Soul Feast", "life Bob -4")]
    [InlineData("no loss", "Soul Feast", "life Alice +4")]
    [InlineData("no loss", "Night's Whisper", "draw Alice|draw Alice")]
    [InlineData("no draw", "Night's Whisper", "life Alice -2")]
    [InlineData("one draw a turn", "Night's Whisper", "draw Alice|life Alice -2")]
    [InlineData("double gain", "Soul Feast", "life Bob -4|life Alice +8")]
    [InlineData("double loss", "Soul Feast", "life Bob -8|life Alice +4")]
    [InlineData("double loss", "Night's Whisper", "draw Alice|draw Alice|life Alice -4")]
    public async Task AReplacementOrAProhibition_AppliesToItsOwnStepOnce(string change, string name, string expected)
    {
        using var game = NewGame();
        await Change(game, change);
        var events = Watch(game);
        await Cast(game, name, Targets(name) ? game.Bob : null);
        await game.ResolveAsync();

        events.Should().Equal(expected.Split('|'));
    }

    // Cards where the engine runs one. It runs no card that changes a life loss or stops every draw, so those are registered.
    private static async Task Change(TestGame game, string change)
    {
        var replacements = game.Services.Replacements;
        switch (change)
        {
            case "no gain":
                var skullcrack = game.Place(game.Alice, "Skullcrack", ZoneType.Hand);
                game.AddMana(game.Alice, "1R");
                (await game.CastAsync(game.Alice, skullcrack, game.Bob)).Should().BeTrue();
                await game.ResolveAsync();
                break;
            case "double gain":
                game.Place(game.Alice, "Boon Reflection");
                break;
            case "one draw a turn":
                game.Place(game.Bob, "Spirit of the Labyrinth");
                break;
            case "no draw":
                replacements.Register(new LambdaReplacement<DrawCardIntent>((_, _) => true, (_, _) => null));
                break;
            default:
                replacements.Register(new LambdaReplacement<LifeLossIntent>((_, _) => true,
                    (loss, _) => change == "no loss" ? null : loss with { Amount = loss.Amount * 2 }));
                break;
        }
    }

    // CR 608.2b: a spell whose every target is illegal does nothing, the life gain included.
    [Theory]
    [InlineData("Soul Feast")]
    [InlineData("Sovereign's Bite")]
    [InlineData("Absorb Vis")]
    public async Task WithItsOnlyTargetIllegal_NothingHappens(string name)
    {
        using var game = NewGame(3);
        var events = Watch(game);
        var card = await Cast(game, name, game.Bob);
        game.Place(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        events.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 800.4a, 608.2b: the target left the game.
    [Fact]
    public async Task WithItsTargetGoneFromTheGame_NothingHappens()
    {
        using var game = NewGame(3);
        await Cast(game, "Soul Feast", game.Bob);
        game.Bob.LoseLife(20);
        game.CheckStateBasedActions();
        var events = Watch(game);
        await game.ResolveAsync();

        events.Should().BeEmpty();
    }

    // CR 707.10, 109.5: a copy's "you" is the copy's controller.
    [Fact]
    public async Task ACopy_DrawsAndLosesForItsOwnController()
    {
        using var game = NewGame();
        await Cast(game, "Night's Whisper", null);
        var events = Watch(game);
        await Copy(game, game.Bob);
        await game.ResolveAsync();

        events.Should().Equal("draw Bob", "draw Bob", "life Bob -2", "draw Alice", "draw Alice", "life Alice -2");
    }

    [Fact]
    public async Task ACopyWithANewTarget_DrainsThatPlayerForTheCopysController()
    {
        using var game = NewGame(3);
        await Cast(game, "Soul Feast", game.Bob);
        var events = Watch(game);
        await Copy(game, game.Carol, game.Alice);
        await game.ResolveAsync();

        events.Should().Equal("life Alice -4", "life Carol +4", "life Bob -4", "life Alice +4");
    }

    private static async Task Copy(TestGame game, Player by, Player? newTarget = null)
    {
        var original = game.Services.Stack.Top!;
        var copier = game.Place(by, "Reverberate", ZoneType.Hand);
        game.AddMana(by, "RR");
        (await game.CastAsync(by, copier, original)).Should().BeTrue();
        if (newTarget is not null)
        {
            game.Script(by).QueueYesNo(true);
            game.Script(by).QueueTargets([newTarget]);
        }
    }

    // The land the line may put onto the battlefield, told apart from every other card here.
    private static void HoldALand(TestGame game, string line)
    {
        if (line.Contains("ay put a land card", StringComparison.Ordinal))
            game.Script(game.Alice).QueueFromHand(HandCards.Hold(game, game.Alice, "Forest"));
    }

    // A surveilled card is kept on top, so it is told apart from a milled one (CR 701.25a).
    private static void KeepSurveilledCards(TestGame game, string line)
    {
        if (Regex.Match(line, @"urveil (\d)") is not { Success: true } surveil) return;
        var seen = game.Alice.Zones.Library.GetCards().Take(int.Parse(surveil.Groups[1].Value)).ToList();
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([], seen));
    }

    // CR 115.1, 601.2c: the only target is offered to exactly the side its words name.
    private static void AssertTargetsOffered(TestGame game, string line)
    {
        if (game.Script(game.Alice).TargetRequestsSeen is not [var only]) return;
        if (line.StartsWith("Target player ", StringComparison.Ordinal)) only.LegalCandidates.Should().BeEquivalentTo(game.Players, line);
        else if (line.StartsWith("Target opponent ", StringComparison.Ordinal))
            only.LegalCandidates.Should().BeEquivalentTo(game.Players.Skip(1), line);
        else if (line.StartsWith("Target creature you control ", StringComparison.Ordinal))
        {
            Bystander(game).Zone.Should().Be(ZoneType.Battlefield, "another player's creature is there to be refused");
            Assert.All(only.LegalCandidates, card => Assert.Same(game.Alice, ((Card)card).Controller));
        }
    }

    [GeneratedRegex(@"\bcreate ((?:a|two|three|four) \d+/\d+ (?:colorless|\w+) (?:[A-Z]\w+ )+(?:artifact |enchantment )?creature tokens?(?: with [a-z]+)?)(?=[.,]| and )", RegexOptions.IgnoreCase)]
    private static partial Regex MakesCreatureTokens();

    // CR 111.3: the tokens are what the words say, once this turn's changes have ended.
    private static void AssertCreatureTokens(TestGame game, string line)
    {
        if (MakesCreatureTokens().Matches(line) is not [var made]) return;
        game.Services.Effects.ExpireEndOfTurn();
        var printed = FixedCreatureTokenSpellInAGameTests.PrintedCohort.Read($"Create {made.Groups[1].Value}.");
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(printed.Subtypes[0])).ToList();
        // A counter a later step put on them is that step's, checked above.
        foreach (var token in tokens)
            token.Counters.Remove(CounterType.PlusOnePlusOne, token.Counters.Count(CounterType.PlusOnePlusOne));
        printed.Compare(game.Alice, tokens, printed.Count);
    }

    private static TestGame NewGame(int seats = 2) =>
        NodePilot.Table.New(deck: [.. Enumerable.Repeat("Plains", 10)], atLeast: seats);

    private static bool IsTopSearch(string words) =>
        words.StartsWith("search your library for ", StringComparison.OrdinalIgnoreCase)
        && words.Contains("then shuffle and put ", StringComparison.Ordinal);

    private static void WatchTopSearch(TestGame game, string printed, List<string> events)
    {
        if (!IsTopSearch(printed)) return;
        var wanted = game.Place(game.Alice, "Swamp", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(card => card == wanted));
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(e =>
            events.Add($"shuffle {e.Player.Name} {e.Player.Zones.Library.CardsView.FirstOrDefault()?.Name}"));
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e => events.Add($"reveal {e.Card.Name}"));
    }

    private static List<string> Watch(TestGame game, string? printed = null)
    {
        var events = new List<string>();
        if (printed is not null)
        {
            var clauses = Clauses(printed);
            if (clauses.Contains(Venture))
                game.Services.EventBus.Subscribe<VentureMarkerMovedEvent>(e => events.Add($"{Venture} {e.Player.Name}"));
            if (clauses.Contains(TakeInitiative))
                game.Services.EventBus.Subscribe<InitiativeTakenEvent>(e => events.Add($"{TakeInitiative} {e.Taker.Name}"));
            if (clauses.Any(words => SkipTurnsEffectGame.Count(words) > 0))
                WatchScheduledSkips(game, events);
        }
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => events.Add($"draw {e.Player.Name}"));
        game.Services.EventBus.Subscribe<LifeChangedEvent>(e => events.Add($"life {e.Player.Name} {e.NewLife - e.PreviousLife:+0;-0}"));
        game.Services.EventBus.Subscribe<DiscardedEvent>(e => events.Add($"discard {e.Player.Name}"));
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e => events.Add($"tap {e.Permanent.Name}"));
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e => events.Add($"untap {e.Permanent.Controller!.Name}"));
        game.Services.EventBus.Subscribe<KeywordActionEvent>(e =>
        {
            // Investigating is shown by the Clue it makes.
            var action = e.Action.ToLowerInvariant();
            if (action is "scry" or "surveil") events.Add($"{action} {e.Player.Name} {e.Amount}");
        });
        game.Services.EventBus.Subscribe<DamageDealtEvent>(e =>
            events.Add($"damage {(e.TargetPlayer?.Name ?? e.TargetCard?.Name)} {e.Amount}"));
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            // The spell itself and a discarded card are no permanent that left.
            if (e.FromZone == ZoneType.Battlefield && e.ToZone is ZoneType.Graveyard or ZoneType.Exile or ZoneType.Hand)
                events.Add($"{(e.ToZone == ZoneType.Graveyard ? "destroy" : e.ToZone == ZoneType.Exile ? "exile" : "return")} {e.Card.Name}");
            // A card put into the graveyard by surveil is kept on top here, so a card from the library is milled.
            if (e.FromZone == ZoneType.Library && e.ToZone == ZoneType.Graveyard) events.Add($"mill {e.Card.Owner!.Name}");
            if (e.FromZone == ZoneType.Graveyard && e.ToZone == ZoneType.Exile) events.Add($"exile {e.Card.Name}");
            if (e.FromZone == ZoneType.Hand && e.ToZone == ZoneType.Library) events.Add($"back {e.Card.Owner!.Name}");
            if (e.FromZone == ZoneType.Hand && e.ToZone == ZoneType.Battlefield && e.ArrivedCard is Permanent entered)
                events.Add($"enter {entered.Controller!.Name} {entered.Name.ToLowerInvariant()}{(entered.IsTapped ? " tapped" : "")}");
            if (e.ToZone == ZoneType.Battlefield && e.ArrivedCard is Permanent { IsToken: true } token)
                events.Add($"token {token.Controller!.Name} {token.Name.ToLowerInvariant().Replace(" token", "")}");
        });
        return events;
    }

    private static void WatchScheduledSkips(TestGame game, List<string> events)
    {
        var turns = game.Services.ExtraTurns;
        var scheduled = game.Players.ToDictionary(player => player, turns.SkipsScheduledFor);
        // Sample before typed handlers record draws. The spell leaving the stack exposes the final queue.
        game.Services.EventBus.SubscribeObserver(_ =>
        {
            foreach (var player in game.Players)
            {
                var count = turns.SkipsScheduledFor(player);
                if (count == scheduled[player]) continue;
                events.Add($"skip {player.Name} {count - scheduled[player]}");
                scheduled[player] = count;
            }
        });
    }

    private static async Task<Card> Cast(TestGame game, string name, Player? target)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        // A card to discard and an artifact to sacrifice, for a printed cost or instruction that needs one.
        game.Place(game.Alice, "Plains", ZoneType.Hand);
        game.Place(game.Alice, "Ornithopter");
        // CR 701.26b: more tapped lands than the words take, to choose from as the spell resolves.
        if (Family.LinesOf(name)[0].Text is var text && text.Contains("ntap up to", StringComparison.Ordinal))
            TappedLands.Put(game, game.Alice, TappedLands.Count(text));
        HoldALand(game, Family.LinesOf(name)[0].Text);
        game.AddMana(game.Alice, Mana);
        ArrangeObjects(game, Family.LinesOf(name)[0].Text);
        KeepSurveilledCards(game, Family.LinesOf(name)[0].Text);
        if (CounterSpellGame.Offer(game, game.Alice, game.Bob, Family.LinesOf(name)[0].Text) is { } offered)
        {
            game.Script(game.Alice).QueueTargets([offered]);
            if (IsPaidCounter(Family.LinesOf(name)[0].Text))
            {
                game.Script(game.Alice).QueueX(TaxX);
                game.Script(game.Bob).QueueYesNo(false);
            }
        }
        else if (target is not null) game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue(name);
        return card;
    }
}
