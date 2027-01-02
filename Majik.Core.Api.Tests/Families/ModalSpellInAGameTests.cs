using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Every mode of every card the family reads, at two and four seats (CR 601.2b, 700.2).
/// The printed words predict the legal targets and the whole table afterwards (see <see cref="PrintedModeOutcome"/>).
/// A choice of one also plays the mode as a spell of its own for comparison.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ModalSpellFamily.FamilyName)]
public sealed partial class ModalSpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    // The games play typed definitions. A legacy spell with an additional cost, such as escalate, keeps its own proof.
    public static bool Selects(CardEntity card) => FamilyCards.IsRow(card)
        && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { Faces: [{ Spell.Effect: EffectDef.Modal }] };

    internal static bool OrdersLibrary(CardEntity card) => Selects(card)
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)!.Faces[0].Spell!.Effect is EffectDef.Modal modal
        && modal.Modes.Any(mode => mode.Text.Contains(" on the bottom of your library in any order", StringComparison.Ordinal)
            && LookAssignmentsObserver.Reads(mode.Text));

    public static readonly Majik.Core.CardText.WholeLineFamily Family =
        FamilyRegistry.LineFamily(ModalSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(card => new ModalSpellInAGameTests().EveryModeDoesWhatItsWordsDoAlone(card));

    // What a mode may name: each side has creatures of several sizes and kinds, an artifact, an enchantment, a
    // planeswalker, graveyard cards and cards in hand.
    private static readonly string[] Battlefield =
        ["Forest", "Grizzly Bears", "Wind Drake", "Craw Wurm", "Shivan Dragon", "Walking Corpse", "Ornithopter",
         "Glorious Anthem", "Jace Beleren",
         "Child of Night", "Sky Skiff", "Wall of Wood", "Swab Goblin"];
    private static readonly string[] Graveyard = ["Hill Giant", "Walking Corpse", "Lightning Bolt", "Forest", "Divination"];
    private static readonly string[] Hand = ["Forest", "Lightning Bolt", "Grizzly Bears"];

    private static TestGame Game(int seats, string card, CardDefinition? definition, bool several)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null,
            definitions: definition is null ? null : new Dictionary<string, CardDefinition> { [card] = definition });
        Table.Count();
        var text = EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!;
        var shuffleHands = text.Contains("shuffles their hand and graveyard", StringComparison.Ordinal);
        foreach (var player in game.Players)
        {
            // The whole-card harness can seat additional players beyond this case's original table.
            if (player.Zones.Library.Count == 0)
                foreach (var name in deck.Deck!) game.Place(player, name, ZoneType.Library);
            foreach (var name in Battlefield)
                // CR 306.5b, 704.5i: with its printed loyalty, or it would be put into the graveyard whatever the spell does.
                if (game.Place(player, name) is Permanent { Name: "Jace Beleren" } jace) jace.Counters.Add(CounterType.Loyalty, 3);
            if (text.Contains(PrintedModeOutcome.AttackThisTurn, StringComparison.Ordinal))
                foreach (var permanent in player.Zones.Battlefield.CardsView.OfType<Permanent>())
                    permanent.ClearSummoningSickness();
            foreach (var name in shuffleHands ? ["Forest"] : Graveyard) game.Place(player, name, ZoneType.Graveyard);
            foreach (var name in shuffleHands ? ["Forest"] : Hand) game.Place(player, name, ZoneType.Hand);
            if (text.Contains("Put your commander into your hand", StringComparison.Ordinal))
                CommanderToHandInAGameTests.Designate(game, player);
        }
        if (text.Contains("target Aura", StringComparison.Ordinal))
        {
            using var scope = game.Game.EnterScope();
            foreach (var player in game.Players)
            {
                var host = player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(body => body.Name == "Grizzly Bears");
                ((Permanent)game.Place(player, "Pacifism")).AttachTo(host);
            }
        }
        if (text.Contains("target land creature", StringComparison.Ordinal))
            foreach (var player in game.Players) game.Place(player, "Dryad Arbor");
        if (text.Contains(PrintedModeOutcome.CreatureSearch, StringComparison.Ordinal))
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        if (text.Contains("all Spirits", StringComparison.Ordinal))
            foreach (var player in game.Players) game.Place(player, "Drogskol Shieldmate");
        if (text.Contains("target Cleric", StringComparison.Ordinal))
            foreach (var player in game.Players)
            {
                game.Place(player, "Soul Warden");
                game.Place(player, "Soul Warden", ZoneType.Graveyard);
            }
        if (text.Contains("artifacts with mana value", StringComparison.Ordinal))
            game.Place(game.Bob, "Dreamstone Hedron");
        // "two target Zombie cards": two of the board's own creature cards of that type are in every graveyard, so the
        // words name two of the caster's and none of another player's (CR 601.2c, 115.3).
        if (TwoCardsOfAKind().Match(text) is { Success: true } two)
        {
            var kind = Enum.Parse<CardSubtype>(two.Groups["kind"].Value);
            var witness = Battlefield.First(name => NamedCardFactory.DeclaredDefinitionOf(name) is { } declared
                ? declared.Faces[0].Printed.Subtypes.Contains(kind)
                : EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine.Split(' ').Contains(two.Groups["kind"].Value));
            foreach (var player in game.Players)
                for (var i = 0; i < 2; i++) game.Place(player, witness, ZoneType.Graveyard);
        }

        if (several)
        {
            // Another effect is in play for every release in this cohort: the spell costs {1} more (CR 601.2f).
            game.Place(game.Bob, "Sphere of Resistance");
            foreach (var player in game.Players)
            {
                game.Place(player, "Bonesplitter");
                ((Permanent)game.Place(player, "Silvercoat Lion")).Tap();
                game.Place(player, "Elite Vanguard");
                foreach (var name in shuffleHands ? new[] { "Forest" } : ["Glorious Anthem", "Jace Beleren", "Bonesplitter"])
                    game.Place(player, name, ZoneType.Graveyard);
                if (text.Contains("Villain card", StringComparison.Ordinal))
                {
                    game.Place(player, "A.I.M. Bot", ZoneType.Graveyard);
                    game.Place(player, "Agent Maria Hill", ZoneType.Graveyard);
                }
            }
        }
        game.SetTurn(game.Alice);
        // "Creature tokens" needs a token on each side.
        if (text.Contains("Creature tokens", StringComparison.Ordinal)
            || text.Contains("sacrifices a creature token", StringComparison.Ordinal))
        {
            using var scope = game.Game.EnterScope();
            foreach (var player in game.Players)
                TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2, [CardSubtype.Soldier], Colors: []), player,
                    game.Services.Zones);
        }
        return game;
    }

    // The mode's words as a spell of their own, on a card of the same name, type and cost.
    private static CardDefinition Alone(CardDefinition modal, ModeDef mode)
    {
        var face = modal.Faces[0].Printed;
        var cost = face.ManaCost ?? "";
        var builder = face.Types.Contains(CardType.Instant)
            ? CardDefinition.Instant(modal.Name, cost) : CardDefinition.Sorcery(modal.Name, cost);
        foreach (var ability in modal.Faces[0].Abilities)
            if (ability is not OptionalCastPriceDef) builder.WithAbility(ability);
        builder.WithSpell(new SpellDef(mode.Targets, mode.Effect));
        return builder.Build();
    }

    // A spell of another player's for a counter mode to name (CR 701.6a): one of the kind its words say, so it is countered
    // and resolves nothing of its own. An artifact is cast on its caster's turn.
    private static async Task CastSpellToCounter(TestGame game, string words, bool several)
    {
        var (name, mana) = words.Contains("sorcery", StringComparison.Ordinal) ? ("Divination", "2U")
            : words.Contains("artifact", StringComparison.Ordinal) ? ("Howling Mine", "2")
            : words.Contains("multicolored", StringComparison.Ordinal) ? ("Lightning Helix", "RW")
            : words.Contains("blue", StringComparison.Ordinal) ? ("Opt", "U")
            : words.Contains("creature spell", StringComparison.Ordinal) && !words.Contains("noncreature", StringComparison.Ordinal)
                ? ("Grizzly Bears", "1G") : ("Shock", "R");
        game.SetTurn(game.Bob);
        var spell = game.Place(game.Bob, name, ZoneType.Hand);
        game.AddMana(game.Bob, several ? mana + "{1}" : mana);
        (await game.CastAsync(game.Bob, spell, name is "Shock" or "Lightning Helix" ? [game.Alice] : [])).Should().BeTrue($"{name} is cast");
        game.SetTurn(game.Alice);
    }

    private static object[] Picks(TestGame game, Card spell, ModeDef mode, List<object> used)
    {
        var chooser = new TargetChooser(game.Alice, spell, SourceIsSpell: true);
        var context = game.Context(game.Alice);
        if (mode.Text.TrimEnd('.') == PrintedModeOutcome.ExileThreeFromOneGraveyard)
            return [.. game.Bob.Zones.Graveyard.CardsView.Take(3)];
        var picks = new List<object>();
        foreach (var spec in mode.Targets)
        for (var needed = 0; needed < Math.Max(1, spec.Min); needed++)
        {
            var pool = TargetEvaluator.Candidates(spec, context, chooser).ToList();
            // Harm goes to another player's, help to the caster's.
            var helps = mode.Effect.DescribeRecipientChange() is { Helps: true };
            var pick = (mode.Text.StartsWith("Untap ", StringComparison.Ordinal)
                ? pool.FirstOrDefault(c => c is Permanent { IsTapped: true }) : null)
                ?? (mode.Text.StartsWith("Switch ", StringComparison.Ordinal)
                    ? pool.OfType<Permanent>().FirstOrDefault(body => !used.Contains(body)
                        && body.GetEffectivePower() != body.GetEffectiveToughness()) : null)
                // "... if it's blue": any permanent may be aimed at, so the proof takes one of that color (CR 608.2c).
                ?? (mode.Text.Split(" if it's ") is [_, var color]
                    ? pool.FirstOrDefault(c => c is Permanent body && !OwnedBy(c, game.Alice)
                        && CurrentCharacteristics.Colors(body).Any(held => held.ToString().Equals(color.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)))
                    : null)
                ?? pool.FirstOrDefault(c => !picks.Contains(c) && !used.Contains(c) && OwnedBy(c, game.Alice) == helps)
                ?? pool.FirstOrDefault(c => !picks.Contains(c) && !used.Contains(c))
                ?? pool.FirstOrDefault(c => !picks.Contains(c));
            pick.Should().NotBeNull($"the mode \"{mode.Text}\" has a target on this board");
            picks.Add(pick!);
            used.Add(pick!);
        }
        return [.. picks];
    }

    private static bool OwnedBy(object candidate, Player player) => candidate switch
    {
        Player other => ReferenceEquals(other, player),
        ICard held => ReferenceEquals(held.Controller ?? held.Owner, player),
        Majik.Core.Stack.IStackObject entry => ReferenceEquals(entry.Controller, player),
        _ => false,
    };

    private static string Snapshot(TestGame game, Card spell, bool checkAttackRequirements)
    {
        var lines = new List<string>();
        lines.Add($"Stack entries: {game.Services.Stack.Count}");
        foreach (var player in game.Players)
        {
            lines.Add($"{player.Name}: life {player.LifeTotal} library {player.Zones.Library.Count}");
            if (checkAttackRequirements)
                lines.Add($"Required attackers: {AttackEachCombatInAGameTests.Request(game, player).RequirementsToObey}");
            foreach (var zone in new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard, ZoneType.Exile })
                lines.Add(zone + ": " + string.Join(", ", player.Zones.GetZone(zone).GetCards()
                    .Where(card => !ReferenceEquals(card, spell))
                    .Select(card => card is Permanent permanent && zone == ZoneType.Battlefield
                        ? $"{card.Name} {(CurrentCharacteristics.IsCreature(card) ? $"{permanent.GetEffectivePower()}/{permanent.GetEffectiveToughness()}" : "")}"
                            + $" tapped={permanent.IsTapped} +1={permanent.Counters.Count(CounterType.PlusOnePlusOne)}"
                            + $" damage={(permanent is Creature creature ? creature.Damage : 0)} loyalty={permanent.Counters.Count(CounterType.Loyalty)}"
                            + $" trample={permanent.HasEffectiveKeyword("Trample")} flying={permanent.HasEffectiveKeyword("Flying")}"
                            + $" indestructible={permanent.HasEffectiveKeyword("Indestructible")} hexproof={permanent.HasEffectiveKeyword("Hexproof")}"
                            + $" fear={permanent.HasEffectiveKeyword("Fear")} haste={permanent.HasEffectiveKeyword("Haste")}"
                            + $" first={permanent.HasEffectiveKeyword("First strike")}"
                            + $" double={permanent.HasEffectiveKeyword("Double strike")} death={permanent.HasEffectiveKeyword("Deathtouch")}"
                            + $" link={permanent.HasEffectiveKeyword("Lifelink")} vigil={permanent.HasEffectiveKeyword("Vigilance")}"
                            + $" unblockable={CurrentCharacteristics.IsCreature(card) && PrintedModeOutcome.Unblockable(game, permanent)}"
                            + $" shield={permanent.HasRegenerationShield}"
                        : card.Name)
                    .Order(StringComparer.Ordinal)));
        }
        if (game.Services.Replacements.HasFiniteDamageShield())
            lines.Add("Damage shields: " + string.Join(", ", DamageShieldWords.Stock(game).Select(pick =>
                $"{DamageShieldWords.Prevented(game, pick, combat: false)}/{DamageShieldWords.Prevented(game, pick, combat: true)}")));
        // A shield with no number shows only in what a source would now deal (CR 615.1).
        if (game.Services.Replacements.Registered<DamageIntent>().OfType<TurnDamageShield>().Any())
        {
            using var scope = game.Game.EnterScope();
            lines.Add("Prevented sources: " + string.Join(", ", game.Players
                .SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(body => body.IsEffectivelyCreature()
                    && PrintedModeOutcome.Dealt(game, body, game.Alice, combat: false) == 0)
                .Select(body => $"{body.Controller!.Name} {body.Name}").Order(StringComparer.Ordinal)));
        }
        return string.Join("\n", lines);
    }

    [GeneratedRegex(@"two target (?<kind>[A-Z]\w+) cards from your graveyard")]
    private static partial Regex TwoCardsOfAKind();

    private static async Task<(string Before, string After)> Play(string card, int seats, int[] modes, CardDefinition? alone,
        IReadOnlyList<ModeDef> chosen, IReadOnlyList<string> words, bool several, OptionalCastPriceDef? paid = null)
    {
        var fixture = alone is not null && alone.Name != card ? alone : null;
        using var game = Game(seats, card, fixture is null ? alone : null, several);
        var spell = fixture is null ? game.Place(game.Alice, card, ZoneType.Hand)
            : game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        if (chosen.Any(mode => mode.Text.StartsWith("Untap ", StringComparison.Ordinal)))
            ((Permanent)game.Place(game.Alice, "Grizzly Bears")).Tap();
        game.AddMana(game.Alice, "{W}{W}{W}{U}{U}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}{C}{C}{C}");
        if (words.Any(text => text.TrimEnd('.') == "Proliferate"))
        {
            var creature = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Craw Wurm");
            creature.Counters.Add(CounterType.PlusOnePlusOne);
            game.Bob.AddPoisonCounters(1);
            game.Bob.GainEnergy(1);
        }
        if (words.Any(text => text.TrimEnd('.') == PrintedModeOutcome.FindArtifact))
        {
            var artifact = game.Place(game.Alice, PrintedModeOutcome.ArtifactWitness, ZoneType.Library);
            game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(candidate => ReferenceEquals(candidate, artifact)));
        }
        if (chosen.Any(mode => mode.Text.Contains("attacking", StringComparison.OrdinalIgnoreCase)))
        {
            using var scope = game.Game.EnterScope();
            var attacker = game.Bob.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == "Grizzly Bears");
            LiveAttack.Announce(LiveAttack.Declare(game.Bob, game.Alice, attacker));
            if (words.Any(text => text.Contains("attacking or blocking", StringComparison.Ordinal)))
                LiveAttack.Block(game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == "Wind Drake"), attacker);
        }
        if (chosen.Any(mode => mode.Text.Contains("multicolored permanent", StringComparison.Ordinal)))
            game.Place(game.Bob, "Watchwolf");
        if (chosen.Any(mode => mode.Text.Contains("nonbasic land", StringComparison.Ordinal)))
            game.Place(game.Bob, "Karakas");
        if (words.Any(word => word.StartsWith(PrintedModeOutcome.CreatureSearch, StringComparison.Ordinal)))
        {
            var creature = game.Alice.Zones.Library.CardsView.Single(card => card.Name == "Grizzly Bears");
            game.Script(game.Alice).QueueLibraryPick(options => options.Single(card => ReferenceEquals(card, creature)));
        }
        foreach (var mode in chosen.Where(mode => mode.Text.StartsWith("Counter target ", StringComparison.Ordinal)))
        {
            if (mode.Text == "Counter target activated or triggered ability.")
                await CounterAbilityGame.Draw(game, game.Bob);
            else
                await CastSpellToCounter(game, mode.Text, several);
        }
        var times = paid?.Kind == OptionalPriceKind.Escalate ? modes.Length - 1 : 1;
        var payment = paid is null ? null : OptionalCastPriceInAGameTests.Supply(game, game.Alice, paid.Costs, times);
        var checkAttackRequirements = words.Any(word => word.TrimEnd('.') == PrintedModeOutcome.AttackThisTurn);
        var before = Snapshot(game, spell, checkAttackRequirements);
        var plainEscalate = paid is null && spell.Definition is { Faces: [var face] }
            && OptionalCastPriceDef.Of(face)?.Kind == OptionalPriceKind.Escalate;
        if (several && modes.Length > 0 && !plainEscalate) game.Script(game.Alice).QueueModes(modes);
        else if (modes.Length == 1) game.Script(game.Alice).QueueMode(modes[0]);
        if (spell.ManaCost.Contains("{X}", StringComparison.Ordinal)) game.Script(game.Alice).QueueX(PrintedModeOutcome.AnnouncedX);
        if (words.Any(text => text.TrimEnd('.') == PrintedModeOutcome.PreventChosenSource))
            game.Script(game.Alice).QueueFromPile(PrintedModeOutcome.ChosenSourceOf(game));
        var chooser = new TargetChooser(game.Alice, spell, SourceIsSpell: true);
        var context = game.Context(game.Alice);
        var used = new List<object>();
        var instructions = new List<PrintedModeOutcome.Instruction>();
        for (var i = 0; i < chosen.Count; i++)
        {
            var mode = chosen[i];
            var picks = Picks(game, spell, mode, used);
            instructions.Add(new(words[i], picks, [.. mode.Targets.SelectMany(spec => Enumerable.Repeat(
                (IReadOnlyList<object>)TargetEvaluator.Candidates(spec, context, chooser).ToList(), Math.Max(1, spec.Min)))]));
            var taken = 0;
            foreach (var spec in mode.Targets)
            {
                var count = mode.Text.TrimEnd('.') == PrintedModeOutcome.ExileThreeFromOneGraveyard ? 3 : Math.Max(1, spec.Min);
                game.Script(game.Alice).QueueTargets(picks[taken..(taken + count)]);
                taken += count;
            }
        }
        var printed = PrintedModeOutcome.Of(game, card, spell, instructions);
        var cast = paid is null ? await game.CastAsync(game.Alice, spell)
            : await game.ActAsync(game.Alice, OptionalCastPriceInAGameTests.Action(
                OptionalCastPriceInAGameTests.PaidWay(game, spell, times)));
        cast.Should().BeTrue(
            $"{card}: {string.Join(" / ", words)} {string.Join("; ", game.Script(game.Alice).ActionsReversed)}");
        if (words.Any(word => word.TrimEnd('.') == PrintedModeOutcome.ExileThreeFromOneGraveyard))
        {
            var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
            Assert.Equal((0, 3, true), (request.MinTargets, request.MaxTargets, request.SameGraveyard));
        }
        payment?.Check();
        printed.Paid(payment);
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        printed.ShouldBe(spell, $"{card} at {seats} seats, {(modes.Length == 0 ? "the words alone" : "the mode choice")}");
        return (before, Snapshot(game, spell, checkAttackRequirements));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [PlaysEveryMode]
    public async Task EveryModeDoesWhatItsWordsDoAlone(string card)
    {
        var definition = NamedCardFactory.DeclaredDefinitionOf(card)!;
        var shape = (EffectDef.Modal)definition.Faces[0].Spell!.Effect;
        var modes = shape.Modes;
        var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(card)!).Single(line => line.IsModal).Parts
            .Skip(1).Select(part => part.Text["• ".Length..]).ToArray();
        printed.Should().HaveCount(modes.Count);
        foreach (var seats in new[] { 2, 4 })
        {
            if (shape.Min == 2)
            {
                // CR 700.2d, 608.2c: distinct modes, selected in reverse order and resolved in printed order.
                for (var first = 0; first < modes.Count - 1; first++)
                for (var next = first + 1; next < modes.Count; next++)
                {
                    var pair = await Play(card, seats, [next, first], null, [modes[first], modes[next]],
                        [printed[first], printed[next]], several: true);
                    pair.After.Should().NotBe(pair.Before, $"{card} at {seats} seats: both printed instructions");
                }
                continue;
            }

            for (var i = 0; i < modes.Count; i++)
            {
                var modal = await Play(card, seats, [i], null, [modes[i]], [printed[i]], shape.Max > 1);
                var alone = await Play(card, seats, [], Alone(definition, modes[i]), [modes[i]], [printed[i]], shape.Max > 1);

                modal.After.Should().Be(alone.After, $"{card} at {seats} seats: {modes[i].Text}");
                if (modes[i].Effect is not EffectDef.ExileThenReturn
                    && !printed[i].EndsWith(", then put them back in any order.", StringComparison.Ordinal))
                    modal.After.Should().NotBe(modal.Before, $"{card} at {seats} seats: {modes[i].Text} does something");
            }
            // The most modes the header allows, announced last first and still done in the order printed (CR 608.2c).
            if (shape.Max > 1 && OptionalCastPriceDef.Of(definition.Faces[0])?.Kind != OptionalPriceKind.Escalate)
                await Play(card, seats, [.. Enumerable.Range(0, shape.Max).Reverse()], null, [.. modes.Take(shape.Max)],
                    [.. printed.Take(shape.Max)], several: true);
        }
    }

    internal static async Task PlayPaid(string card)
    {
        var face = NamedCardFactory.DeclaredDefinitionOf(card)!.Faces[0];
        var shape = (EffectDef.Modal)face.Spell!.Effect;
        var paid = OptionalCastPriceDef.Of(face)!;
        var modes = shape.Modes;
        var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(card)!).Single(line => line.IsModal).Parts
            .Skip(1).Select(part => part.Text["• ".Length..]).ToArray();
        foreach (var seats in new[] { 2, 4 })
            await Play(card, seats, [.. Enumerable.Range(0, modes.Count).Reverse()], null, modes, printed,
                several: true, paid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGraveyardExileModeRejectsAMissingExileOrTheWrongGraveyards(bool missing)
    {
        foreach (var (card, words, wrong) in new[]
        {
            ("Farewell", "Exile all graveyards.", DamagedPlayers.Opponents),
            ("Jund Charm", "Exile target player's graveyard.", DamagedPlayers.Each),
            ("Return to Nature", "Exile target card from a graveyard.", DamagedPlayers.Each),
        })
        {
            var row = EmbeddedCardRepository.Shared.GetByName(card)!;
            var definition = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row).Card).Definition;
            if (!CardImplementation.IsPlayable(row, out _))
                definition = ScenarioKit.WithFixtureName(definition, "Modal graveyard fixture");
            var shape = Assert.IsType<EffectDef.Modal>(definition.Faces[0].Spell!.Effect);
            var mode = Assert.Single(shape.Modes, candidate => candidate.Text == words);
            await Play(card, 4, [], Alone(definition, mode), [mode], [words], several: true);

            var effect = missing ? (EffectDef)new EffectDef.Draw(new QuantityDef.Fixed(0))
                : new EffectDef.ExileFromGraveyards(new GraveyardCards.AllOf(wrong));
            var altered = Alone(definition, new ModeDef(words, mode.Targets, effect));
            await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(
                () => Play(card, 4, [], altered, [mode], [words], several: true));
        }
    }

    public static TheoryData<string> CardsWithATwoCardReturn()
    {
        var data = new TheoryData<string>();
        foreach (var card in Family.PlayedCards()
            .Where(card => TwoCardsOfAKind().IsMatch(EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!)))
            data.Add(card);
        return data;
    }

    /// <summary>CR 601.2c, 115.3, 702.73a, 608.2b: two different cards of the type in your own graveyard, a changeling
    /// card that is no creature among them; without two the mode is not chosen; what has left doesn't come back.</summary>
    [Theory]
    [MemberData(nameof(CardsWithATwoCardReturn))]
    public async Task ATwoCardReturnNamesTwoCardsAndReturnsWhatIsStillThere(string card)
    {
        var modes = ((EffectDef.Modal)NamedCardFactory.DeclaredDefinitionOf(card)!.Faces[0].Spell!.Effect).Modes;
        var index = Enumerable.Range(0, modes.Count).Single(i => TwoCardsOfAKind().IsMatch(modes[i].Text));
        var kind = Enum.Parse<CardSubtype>(TwoCardsOfAKind().Match(modes[index].Text).Groups["kind"].Value);
        var cost = EmbeddedCardRepository.Shared.GetByName(card)!.ManaCost!;

        foreach (var seats in new[] { 2, 4 })
        foreach (var gone in new[] { 0, 1, 2 })
        {
            using var game = Game(seats, card, null, several: false);
            var you = game.Alice;
            var spell = (Card)game.Place(you, card, ZoneType.Hand);
            var changeling = (Card)game.Place(you, "Nameless Inversion", ZoneType.Graveyard);
            game.AddMana(you, cost);
            var offered = TargetEvaluator.Candidates(modes[index].Targets[0], game.Context(you),
                new TargetChooser(you, spell, SourceIsSpell: true)).Cast<Card>().ToList();
            offered.Should().Contain(changeling).And.OnlyContain(candidate => ReferenceEquals(candidate.Owner, you)
                && candidate.Zone == ZoneType.Graveyard && (candidate == changeling || candidate.HasSubtype(kind)));
            var named = new[] { changeling, offered.First(candidate => candidate != changeling) };
            var others = you.Zones.Graveyard.CardsView.Where(held => !named.Contains(held)).ToList();
            game.Script(you).QueueMode(index);
            game.Script(you).QueueTargets(named);

            (await game.CastAsync(you, spell)).Should().BeTrue();
            using (game.Game.EnterScope())
                foreach (var left in named.Take(gone))
                    game.Services.Zones.MoveCard(left, ZoneType.Graveyard, ZoneType.Exile);
            await game.ResolveAsync();

            named.Select(held => held.Zone).Should().Equal(
                Enumerable.Range(0, 2).Select(i => i < gone ? ZoneType.Exile : ZoneType.Hand), $"{gone} gone, {seats} seats");
            spell.Zone.Should().Be(ZoneType.Graveyard);
            others.Should().OnlyContain(held => held.Zone == ZoneType.Graveyard);
        }

        // One card of the type, and no creature card: one mode has no second target and the other none at all, so the
        // spell can't be cast (CR 601.2b, 601.2c, 700.2a).
        using var alone = Game(2, card, null, several: false);
        using (alone.Game.EnterScope())
            foreach (var other in alone.Alice.Zones.Graveyard.CardsView.ToList())
                alone.Services.Zones.MoveCard(other, ZoneType.Graveyard, ZoneType.Exile);
        alone.Place(alone.Alice, "Nameless Inversion", ZoneType.Graveyard);
        var refused = alone.Place(alone.Alice, card, ZoneType.Hand);
        alone.AddMana(alone.Alice, cost);

        (await alone.CastAsync(alone.Alice, refused)).Should().BeFalse();

        refused.Zone.Should().Be(ZoneType.Hand);
        alone.Alice.ManaPool.IsEmpty.Should().BeFalse("nothing was paid");
    }

    [Fact]
    public void EveryLineTheFamilyClaimsIsProved()
    {
        var proofs = DeckValidation.DeckValidation.Proofs();
        Family.Claims().Should().NotBeEmpty().And.OnlyContain(claim => proofs[claim.Item1].Any());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModeWithoutATargetIsNotOffered(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        var spell = game.Place(game.Alice, "Abrade", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{R}");
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeFalse("no mode has a target (CR 700.2a, 601.2c)");

        spell.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.IsEmpty.Should().BeFalse("nothing was paid");
    }
}
