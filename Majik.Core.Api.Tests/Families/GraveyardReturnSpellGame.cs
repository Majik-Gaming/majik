using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="GraveyardReturnSpellFamily"/>. Every seat has the same graveyard of unlike cards. The spell may
/// choose exactly the cards of its controller's graveyard that its printed words name (<see cref="Words"/>, read here apart
/// from the engine's reader); what it chooses goes where the words say and every other card stays (CR 400.7, 608.2b).
/// </summary>
internal static class GraveyardReturnSpellGame
{
    internal static readonly string[] Graveyard =
    [
        "Grizzly Bears", "Soul Warden", "Goblin Guide", "Serra Angel", "Hill Giant", "Watchwolf", "Walking Corpse", "Vampire Nighthawk",
        "Llanowar Elves", "Ant-Man, Scott Lang", "Ornithopter", "Mind Stone", "Glorious Anthem", "Forest", "Seat of the Synod",
        "Lightning Bolt", "Divination", "Jace Beleren", "Boggart Birth Rite", "Giant Growth", "Terminate",
    ];

    internal static readonly string[] Deck = ScenarioKit.Library;

    private static WholeLineFamily Family => FamilyRegistry.LineFamily(GraveyardReturnSpellFamily.FamilyName);

    /// <summary>The destination and the target words of a reading.</summary>
    internal static (string To, string Words) Parts(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        return (parts[0], parts[1].Replace(" &", ",", StringComparison.Ordinal));
    }

    internal static int Most(string words) => CountIsX(words) ? ChosenX
        : words.StartsWith("any number of ", StringComparison.Ordinal) ? int.MaxValue
        : Regex.Match(words, "^(?:up to )?(one|two|three|four|five|six) (?:other )?target ") is { Success: true } m
            ? Array.IndexOf(["one", "two", "three", "four", "five", "six"], m.Groups[1].Value) + 1 : 1;

    /// <summary>The cards of <paramref name="you"/>'s graveyard the printed words name.</summary>
    internal static IReadOnlyList<Card> Named(Player you, string words, int? maximum = null) =>
        [.. you.Zones.Graveyard.GetCards().OfType<Card>().Where(card => Words(words, card, maximum))];

    internal const int ChosenX = 2;

    private static bool CountIsX(string words) => words.StartsWith("X target ", StringComparison.Ordinal);

    internal static bool AnnouncesX(string words) => CountIsX(words) || words.Contains(" with mana value X or less", StringComparison.Ordinal);

    internal static void FundX(TestGame game, Player you, string words)
    {
        if (!AnnouncesX(words)) return;
        game.AddMana(you, "CC");
        game.Script(you).QueueX(ChosenX);
    }

    // The words read as a person reads them: the mana value bound, then the noun before "card".
    private static bool Words(string words, Card card, int? maximum)
    {
        var text = words[(words.IndexOf("target ", StringComparison.Ordinal) + "target ".Length)..];
        var bound = Regex.Match(text, @" (?:each )?with mana value (?:(?<number>\d+|X) or less|less than or equal to .+)$");
        if (bound.Success)
        {
            // A card of the scene that is not a printed one (a fixture spell) is nothing the words name.
            if (EmbeddedCardRepository.Shared.GetByName(card.Name) is not { } row) return false;
            var number = bound.Groups["number"].Value;
            var limit = number.Length == 0 || number == "X" ? maximum ?? ChosenX
                : int.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
            if (row.Cmc > limit) return false;
            text = text[..bound.Index];
        }

        var noun = Regex.Replace(text, "(^| )cards?$", "");
        if (noun.Length == 0) return true;
        var types = new[] { CardType.Instant, CardType.Sorcery };
        if (noun == "permanent") return !types.Any(card.HasType);
        if (noun == "noncreature, nonland") return !card.HasType(CardType.Creature) && !card.HasType(CardType.Land);
        if (noun == "nonland permanent") return !types.Any(card.HasType) && !card.HasType(CardType.Land);
        if (noun.Contains(" or ", StringComparison.Ordinal)) return noun.Split(" or ").Any(word => Is(word, card));
        return noun.Split(' ').All(word => Is(word, card));
    }

    private static bool Is(string word, Card card)
    {
        if (word.StartsWith("non-", StringComparison.Ordinal) && Enum.TryParse<CardSubtype>(word[4..], out var excluded))
            return !card.HasSubtype(excluded);
        if (word == "historic")
            return card.HasType(CardType.Artifact) || card.HasSupertype(CardSupertype.Legendary) || card.HasSubtype(CardSubtype.Saga);
        if (word == "permanent") return CurrentCharacteristics.IsPermanentCard(card);
        if (word == "multicolored") return CardColors.GetColors(card).Count > 1;
        if (word is "white" or "blue" or "black" or "red" or "green")
            return CardColors.GetColors(card).Contains(Enum.Parse<ManaColor>(word, true));
        return char.IsUpper(word[0]) ? card.HasSubtype(Enum.Parse<CardSubtype>(word))
            : card.HasType(Enum.Parse<CardType>(word, true));
    }

    internal static void Stock(TestGame game)
    {
        foreach (var player in game.Players)
            foreach (var name in Graveyard)
                game.Place(player, name, ZoneType.Graveyard);
    }

    /// <summary>What another line of the card costs beside its mana (CR 601.2b, 118.8): an artifact of the caster's to
    /// sacrifice.</summary>
    private static void PayableCosts(TestGame game, CardEntity row, Player caster) =>
        ScenarioKit.SupplyPrintedCastCosts(game, caster, row);

    private static FoundLine ReadingOf(string name) =>
        Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;

    private static string ManaOf(FaceCast face) => SpellLines.Mana(face.ManaCost?.Replace("{X}", "", StringComparison.Ordinal));

    /// <summary>The cards picked: the first the words name, as many as the words take, at most three.</summary>
    internal static List<Card> Pick(IReadOnlyList<Card> named, string words) => [.. named.Take(Math.Min(3, Most(words)))];

    internal static List<Card> Others(TestGame game, IReadOnlyCollection<Card> picked) =>
        [.. game.Players.SelectMany(p => p.Zones.Graveyard.GetCards().OfType<Card>()).Where(c => !picked.Contains(c))];

    /// <summary>Each picked card went where the reading sends it, under its owner, and nothing else left a graveyard.</summary>
    internal static void Returned(IReadOnlyList<Card> picked, IReadOnlyList<Card> others, Player you, LineReading reading)
    {
        var (to, _) = Parts(reading);
        if (to is GraveyardReturnSpellFamily.ToLibrary or "library-bottom")
        {
            var library = you.Zones.Library.GetCards();
            var placed = to == "library-bottom" ? library.TakeLast(picked.Count) : library.Take(picked.Count);
            placed.Should().BeEquivalentTo(picked, "the chosen cards occupy the printed end of your library");
            others.Where(card => card.Zone != ZoneType.Graveyard).Should().BeEmpty();
            return;
        }
        foreach (var card in picked)
        {
            if (to == GraveyardReturnSpellFamily.ToHand)
            {
                card.Zone.Should().Be(ZoneType.Hand, $"{card.Name} was a target of \"{reading.Parameters}\"");
                card.Owner!.Zones.Hand.GetCards().Should().Contain(card);
                continue;
            }

            card.Zone.Should().Be(ZoneType.Battlefield, $"{card.Name} was a target of \"{reading.Parameters}\"");
            var permanent = (Permanent)card;
            permanent.Controller.Should().BeSameAs(you, "it enters under the control of the player who puts it there");
            permanent.IsTapped.Should().Be(to == "battlefield-tapped");
            if (to == "battlefield-suspect")
            {
                permanent.IsSuspected.Should().BeTrue();
                permanent.HasEffectiveKeyword("Menace").Should().BeTrue();
                Combat.CombatAbilities.HasCantBlock(permanent).Should().BeTrue();
            }
        }

        others.Where(c => c.Zone != ZoneType.Graveyard).Should().BeEmpty("only the targets leave a graveyard");
    }

    internal static async Task Plays(string name, Variant variant)
    {
        if (SpellParagraphsInAGameTests.FirstInstructionThenDraws(name))
        {
            await SpellParagraphsInAGameTests.Plays(name, variant);
            return;
        }
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = ReadingOf(name);
        var reading = line.Reading;
        var face = FaceCast.Printing(row, PrintedLines.Of(row)[line.Line]);
        var (_, words) = Parts(reading);
        using var game = Table.New(variant, Deck);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var caster = variant == Variant.Copy ? owner : you;
        game.SetTurn(caster);
        Stock(game);
        var named = Named(caster, words);
        named.Should().NotBeEmpty($"the graveyard has something \"{words}\" names");
        var picked = Pick(named, words);
        var others = Others(game, picked);
        PayableCosts(game, row, caster);

        Card spell;
        game.Script(caster).QueueTargets(picked.Cast<object>().ToList());
        FundX(game, caster, words);
        if (!ReferenceEquals(owner, you) && variant != Variant.Copy)
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            game.AddMana(you, ManaOf(face));
            var way = face.Half is null ? PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost
                : CastOptions.Candidates(you, game.Context(you)).Single(option => ReferenceEquals(option.Card, spell) && face.Matches(option)).Alternative;
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue($"{name} is cast");
        }
        else
        {
            spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, ManaOf(face));
            (await game.ActAsync(caster, face.Cast(spell))).Should()
                .BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        }

        game.Script(caster).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.OfType<Card>().Should().BeEquivalentTo(named, $"these are what \"{words}\" names");

        if (variant == Variant.Copy)
        {
            // CR 707.10, 707.10c, 109.5: "your graveyard" of the copy is the copier's, who chooses among it.
            var theirs = Named(you, words);
            var seconds = Pick(theirs, words);
            var original = game.Services.Stack.GetAll().Single();
            var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(you, "RR");
            game.Script(you).QueueTargets([original]);
            // The copy is asked about each of the original's targets in turn.
            foreach (var second in seconds) game.Script(you).QueueTargets([second]);
            others = Others(game, [.. picked, .. seconds]);
            (await game.CastAsync(you, copier)).Should().BeTrue("the spell is copied");
            await game.ResolveAsync();
            Returned(seconds, [], you, reading);
            Returned(picked, others.Where(c => c.Name != ScenarioKit.SpellCopier).ToList(), caster, reading);
        }
        else
        {
            await game.ResolveAsync();
            Returned(picked, others, you, reading);
        }

        var fromHand = ReferenceEquals(owner, you) || variant == Variant.Copy;
        spell.Zone.Should().Be(fromHand ? ReboundKeywordProofTests.HandCastDestination(row) : ZoneType.Graveyard,
            "CR 608.2n, 702.88a");
    }

    /// <summary>CR 608.2b, 701.6a, 400.7: a countered spell returns nothing; a target that left the graveyard and came back is
    /// a new object the spell does not return.</summary>
    internal static async Task CounteredAndMoved(string name, Variant variant)
    {
        if (SpellParagraphsInAGameTests.FirstInstructionThenDraws(name))
        {
            await SpellParagraphsInAGameTests.CounteredThenCastAgain(name);
            return;
        }
        _ = variant;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = ReadingOf(name);
        var reading = line.Reading;
        var face = FaceCast.Printing(row, PrintedLines.Of(row)[line.Line]);
        var (_, words) = Parts(reading);
        using var game = Table.New(Variant.Plain, Deck);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        Stock(game);
        var picked = Pick(Named(you, words), words);
        var others = Others(game, picked);

        var spell = game.Place(you, name, ZoneType.Hand);
        PayableCosts(game, row, you);
        game.AddMana(you, ManaOf(face));
        FundX(game, you, words);
        game.Script(you).QueueTargets(picked.Cast<object>().ToList());
        (await game.ActAsync(you, face.Cast(spell))).Should().BeTrue();
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();
        picked.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard, "a countered spell does not resolve (CR 701.6a)");

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        PayableCosts(game, row, you);
        game.AddMana(you, ManaOf(face));
        FundX(game, you, words);
        game.Script(you).QueueTargets(picked.Cast<object>().ToList());
        (await game.ActAsync(you, face.Cast(spell))).Should().BeTrue();
        await StormKeywordProofTests.CounterStormForTheSpellBody(game, spell, foe);
        var moved = picked[0];
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(moved, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(moved, ZoneType.Exile, ZoneType.Graveyard);
        }

        await game.ResolveAsync();
        moved.Zone.Should().Be(ZoneType.Graveyard, "the new object was never the target (CR 400.7, 608.2b)");
        Returned([.. picked.Skip(1)], others.Where(c => !ReferenceEquals(c, spell) && c.Name != "Counterspell").ToList(), you, reading);
    }
}
