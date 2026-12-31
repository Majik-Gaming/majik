using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Records = Majik.Core.Api.Tests.DeckValidation.DeckValidation;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="DrawCardsFamily"/> (#5969): an instant or a sorcery that prints "Draw N cards." is cast
/// by name and resolved, in the seating a scenario says (line-shape proof design 4.6). Whoever controls the spell draws the
/// top <c>N</c> cards of their own library one at a time as it resolves, nobody else does (CR 109.5, 121.1, 121.2), and the
/// spell is put into its owner's graveyard as it finishes (CR 608.2n). The card's other paragraphs are other instructions of
/// the same spell: they are answered here so that the game goes on (a target, a scry, a surveil, a proliferate), and what they
/// do is their own proof's. A required discard has cards available in the caster's hand before the cast.
/// </summary>
internal static class DrawSpellGame
{
    private static readonly DrawCardsFamily Family = (DrawCardsFamily)FamilyRegistry.LineFamily("draw-cards");

    /// <summary>The kinds of other paragraph this game drives, by the family that reads them: a card whose every other
    /// paragraph is one of them, or has a game of its own in a done record, is played here.</summary>
    internal static readonly IReadOnlySet<string> DrivenFamilies = new HashSet<string>(StringComparer.Ordinal)
    {
        "target-creature-gets", PumpUntilEndOfTurnFamily.FamilyName, "cycling", PrintedSacrificeCostFamily.FamilyName, "zone-keyword", "proliferate", "scry", "surveil", "mill", HarmonizeKeywordFamily.FamilyName, "convoke",
    };

    private static readonly Lazy<IReadOnlySet<(string Card, int Line)>> Attributed =
        new(() => Records.Attributed().Select(a => a.Item1).ToHashSet());

    /// <summary>The other whole-line family that reads this paragraph of the card: <c>null</c> for none.</summary>
    internal static string? FamilyOf(CardEntity card, PrintedLine line) =>
        FamilyRegistry.LineFamilies.FirstOrDefault(f => f.Name != Family.Name && f.Reads(card, line.RecordText))?.Name;

    /// <summary>Whether this game drives the paragraph: a family of <see cref="DrivenFamilies"/> reads it, or a done record
    /// holds a real-game test of it (a cost, a choice or an effect with a game of its own).</summary>
    internal static bool Drives(CardEntity card, PrintedLine other) =>
        (FamilyOf(card, other) is { } name && (DrivenFamilies.Contains(name)
            || name == FlashbackKeywordFamily.FamilyName && NamedCardFactory.DeclaredDefinitionOf(card.Name)
                ?.Faces[0].Abilities.OfType<CastWayDef>().Any() == true
            || name == PricedGraveyardCastFamily.FamilyName && PricedGraveyardCastInAGameTests.Selects(card)
            || name == DiscardCastFamily.FamilyName && DiscardCastLineGames.Selects(card)
            || name == AdditionalLandPlaySpellFamily.FamilyName && AdditionalLandPlaySpellInAGameTests.Plays(card, other)
            || name == OwnSpellCostFamily.FamilyName && OwnSpellCostInAGameTests.PlaysCost(card, other)
            // The spell's own cost: these games hold the printed cost, which pays the lowered one (CR 601.2f).
            || name == SelfCostReductionFamily.FamilyName))
        || OptionalCastPriceInAGameTests.PlaysPrice(card, other)
        || AlternativeCastPriceInAGameTests.PlaysPrice(card, other)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities.OfType<EscapeDef>().Any() == true
            && FamilyRegistry.LineFamily(EscapeKeywordFamily.FamilyName).Reads(card, other.RecordText)
        || Attributed.Value.Contains((card.Name, other.Number));

    private static string Mana(CardEntity row) => SpellLines.Mana(row.ManaCost);

    /// <summary>What a card's other paragraphs ask of the game: the targets of the cast and what a resolving instruction asks.</summary>
    private sealed record Needs(bool Creature, bool Player, int Mills, int Scry, int Surveil, bool Proliferate, int Discards)
    {
        internal bool Targets => Creature || Player;
    }

    private static readonly Regex Count = new(@"\d+|\b(?:one|two|three|four|five)\b", RegexOptions.CultureInvariant);

    private static Needs NeedsOf(CardEntity row)
    {
        var lines = PrintedLines.Of(row).Where(l => l.Number > 0).Select(l => (Family: FamilyOf(row, l), l.RecordText)).ToList();
        // "Scry 2." or "Target player mills two cards.": the number the paragraph names.
        int Number(string family) => lines.Where(l => l.Family == family).Select(l => Count.Match(l.RecordText).Value)
            .Select(v => char.IsDigit(v[0]) ? int.Parse(v, CultureInfo.InvariantCulture) : LineText.NumberOf(v)).FirstOrDefault();
        var mill = lines.Any(l => l.Family == "mill");
        var pump = (PumpUntilEndOfTurnFamily)FamilyRegistry.LineFamily(PumpUntilEndOfTurnFamily.FamilyName);
        var targetsCreature = lines.Any(l => l.Family == "target-creature-gets"
            || (l.Family == pump.Name && pump.Read(row, l.RecordText) is { } read && pump.DefineSpell(read) is { Targets.Count: > 0 }));
        return new Needs(targetsCreature, mill, mill ? Number("mill") : 0,
            Number("scry"), Number("surveil"), lines.Any(l => l.Family == "proliferate"), ScenarioKit.RequiredDiscardCount(row.OracleText));
    }

    private static void SupplyDiscards(TestGame game, Needs needs, Player caster)
    {
        for (var i = 0; i < needs.Discards; i++) game.Place(caster, "Forest", ZoneType.Hand);
    }

    /// <summary>The answers <paramref name="player"/> gives to what the card's other paragraphs ask as the spell resolves:
    /// every card they look at stays on top, and proliferate chooses nothing.</summary>
    private static void Answer(TestGame game, Needs needs, Player player)
    {
        var script = game.Script(player);
        var top = player.Zones.Library.GetCards().Take(Math.Max(needs.Scry, needs.Surveil)).ToList();
        if (needs.Scry > 0)
            script.QueueScryDecision(new ScryAction.ScryDecision([], [.. top.Take(needs.Scry)]));
        if (needs.Surveil > 0)
            script.QueueSurveilDecision(new SurveilAction.SurveilDecision([], [.. top.Take(needs.Surveil)]));
        if (needs.Proliferate)
            script.QueueChoice(_ => []);
    }

    /// <summary>The objects the spell is cast at: a creature of <paramref name="foe"/>, or the player.</summary>
    private static object[] TargetsOf(TestGame game, Needs needs, Player foe) =>
        needs.Creature ? [game.Place(foe, "Grizzly Bears")] : needs.Player ? [foe] : [];

    /// <summary>One game of the card under <paramref name="variant"/>. The spell's controller draws; every other seat keeps what
    /// it had but for what the card's other paragraphs name (a milled library, a pumped creature).</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        // A card whose paragraphs make one spell is played whole: each line in its printed order (CR 608.2c).
        if (SpellParagraphsInAGameTests.Composes(name))
        {
            await SpellParagraphsInAGameTests.Plays(name, variant);
            return;
        }

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = ((WholeLineFamily)Family).LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;
        var n = int.Parse(line.Parameters, CultureInfo.InvariantCulture);
        var needs = NeedsOf(row);
        var sorcery = LineText.IsA(row, "Sorcery");

        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var foe = table.Foe;
        // A sorcery is cast in its caster's own main phase; an instant at the seat the scenario puts the controller in.
        var cast = variant == Variant.Copy ? owner : you;
        if (sorcery || variant == Variant.Copy) game.SetTurn(cast);

        var targets = TargetsOf(game, needs, foe);
        var drawn = game.Record<CardDrawnEvent>();
        var seats = game.Players.ToList();
        var before = Snapshot.Of(game);
        var libraries = seats.ToDictionary(p => p, p => p.Zones.Library.GetCards().ToList());
        var hands = seats.ToDictionary(p => p, p => p.Zones.Hand.GetCards().ToList());
        // The cast consumes these cards. Copying a spell does not pay its cost (CR 707.10).
        SupplyDiscards(game, needs, cast);
        ScenarioKit.SupplyPrintedCastCosts(game, cast, row, includeDiscard: false);

        Card spell;
        if (variant == Variant.Copy)
        {
            // CR 707.10: the owner casts it, the other player copies it; each controls the spell they made and draws for it.
            Answer(game, needs, you);
            Answer(game, needs, owner);
            await ScenarioKit.CastAndCopy(game, owner, you, name, Mana(row), targets);
            spell = owner.Zones.Graveyard.GetCards().OfType<Card>().Should().ContainSingle(c => c.Name == name).Which;
            // Each spell does its instructions in printed order as it resolves, the copy first (CR 608.2c, 707.10): what
            // the first one milled from the library the second one draws from is not drawn.
            var library = seats.ToDictionary(p => p, p => libraries[p].ToList());
            var expected = new List<(Player Player, ICard Card)>();
            foreach (var controller in new[] { you, owner })
            {
                if (needs.Player) library[foe].RemoveRange(0, Math.Min(needs.Mills, library[foe].Count));
                var take = library[controller].Take(n).ToList();
                library[controller].RemoveRange(0, take.Count);
                expected.AddRange(take.Select(c => (controller, c)));
            }
            drawn.Select(d => (d.Player, d.Card)).Should().Equal(expected,
                "the copy resolves first, so its controller draws first, then the original's (CR 608.2, 707.10)");
            you.Zones.Hand.GetCards().Should().Equal(expected.Where(e => e.Player == you).Select(e => e.Card));
            owner.Zones.Hand.GetCards().Should().Equal(expected.Where(e => e.Player == owner).Select(e => e.Card));
            you.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal([ScenarioKit.SpellCopier],
                "a copy of a spell is no card, and is not put into a graveyard (CR 707.10a)");
            foreach (var other in seats.Where(p => p != you && p != owner))
                ScenarioKit.Unchanged(before, Snapshot.Of(game), seats.IndexOf(other));
            game.Services.Stack.GetAll().Should().BeEmpty();
            return;
        }

        if (!ReferenceEquals(owner, you))
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            game.AddMana(you, Mana(row));
            Answer(game, needs, you);
            foreach (var target in targets) game.Script(you).QueueTargets([target]);
            var way = PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue(
                $"{name} is cast from exile by {you.Name} ({CardImplementation.RefusalOf(spell)?.Reason})");
        }
        else
        {
            spell = game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, Mana(row));
            Answer(game, needs, you);
            (await game.CastAsync(you, spell, targets)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        }

        // CR 608.2: nothing is drawn as the spell is cast.
        drawn.Should().BeEmpty("a spell draws as it resolves, not as it is cast");
        you.Zones.Hand.GetCards().Should().Equal(hands[you].Where(c => !ReferenceEquals(c, spell)));
        game.Services.Stack.GetAll().Should().ContainSingle();

        await game.ResolveAsync();

        drawn.Select(d => d.Player).Should().AllBeEquivalentTo(you).And.HaveCount(n, $"{name} draws {n}, one card at a time (CR 121.2)");
        drawn.Select(d => d.Card).Should().Equal(libraries[you].Take(n), "the top of the controller's own library, in order (CR 121.1, 109.5)");
        you.Zones.Hand.GetCards().Should().Equal([.. hands[you].Where(c => !ReferenceEquals(c, spell)), .. libraries[you].Take(n)]);
        you.Zones.Library.GetCards().Should().Equal(libraries[you].Skip(n));
        owner.Zones.Graveyard.GetCards().Should().Contain(spell, "the spell is put into its owner's graveyard as it finishes (CR 608.2n)");
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();

        foreach (var other in seats.Where(p => !ReferenceEquals(p, you)))
        {
            other.Zones.Hand.GetCards().Should().Equal(hands[other], $"{other.Name} did not control the spell (CR 109.5)");
            other.LifeTotal.Should().Be(20);
            other.HasLost.Should().BeFalse();
            var milled = needs.Player && ReferenceEquals(other, foe) ? needs.Mills : 0;
            other.Zones.Library.GetCards().Should().Equal(libraries[other].Skip(milled), $"{other.Name}'s library lost only what the spell names");
            if (!ReferenceEquals(other, owner) && !ReferenceEquals(other, foe))
                ScenarioKit.Unchanged(before, Snapshot.Of(game), seats.IndexOf(other));
        }
    }

    /// <summary>CR 608.2b, 400.7: the spell is countered as it waits, so it draws nothing and leaves the stack; the same card
    /// cast again is a new object that resolves once and draws exactly its number of cards, for nobody else.</summary>
    internal static async Task CounteredThenCastAgain(string name, Variant variant)
    {
        _ = variant;
        if (SpellParagraphsInAGameTests.Composes(name))
        {
            await SpellParagraphsInAGameTests.CounteredThenCastAgain(name);
            return;
        }

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var n = int.Parse(((WholeLineFamily)Family).LinesOf(name).Single().Parameters, CultureInfo.InvariantCulture);
        var needs = NeedsOf(row);
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var foe = game.Bob;
        var targets = TargetsOf(game, needs, foe);
        var drawn = game.Record<CardDrawnEvent>();
        var top = you.Zones.Library.GetCards().Take(n).ToList();

        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, Mana(row));
        SupplyDiscards(game, needs, you);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row, includeDiscard: false);
        Answer(game, needs, you);
        (await game.CastAsync(you, spell, targets)).Should().BeTrue();
        var onTheStack = game.Services.Stack.GetAll().Single();
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", onTheStack);
        await game.ResolveAsync();

        drawn.Should().BeEmpty("a countered spell does not resolve, so none of its instructions is done (CR 701.6a)");
        spell.Zone.Should().Be(ZoneType.Graveyard);
        you.Zones.Hand.GetCards().Should().BeEmpty();

        var first = spell.Ref;
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        spell.Ref.Should().NotBe(first, "the card is a new object in its new zone (CR 400.7)");
        game.AddMana(you, Mana(row));
        SupplyDiscards(game, needs, you);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row, includeDiscard: false);
        (await game.CastAsync(you, spell, targets)).Should().BeTrue("the new object is cast as a new spell");
        await game.ResolveAsync();

        drawn.Select(d => d.Card).Should().Equal(top, "it draws once, not once for each time the card was cast");
        you.Zones.Hand.GetCards().Should().Equal(top);
        foe.Zones.Hand.GetCards().Should().BeEmpty();
    }

    /// <summary>CR 121.4, 121.6a, 704.5b: the controller's library holds one card too few: the spell draws what is there,
    /// and the controller loses as state-based actions are next checked; nobody else does.</summary>
    internal static async Task OneCardShort(string name)
    {
        if (SpellParagraphsInAGameTests.Composes(name))
        {
            await SpellParagraphsInAGameTests.WithNoCardToDraw(name);
            return;
        }

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var n = int.Parse(((WholeLineFamily)Family).LinesOf(name).Single().Parameters, CultureInfo.InvariantCulture);
        var needs = NeedsOf(row);
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library.Take(n - 1).ToArray()), bob: new(Deck: ScenarioKit.Library));
        var targets = TargetsOf(game, needs, game.Bob);
        var drawn = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, Mana(row));
        SupplyDiscards(game, needs, game.Alice);
        ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row, includeDiscard: false);
        Answer(game, needs, game.Alice);
        (await game.CastAsync(game.Alice, spell, targets)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        await game.ResolveAsync();

        drawn.Should().HaveCount(n - 1, "only the cards that are there are drawn (CR 121.6a)");
        // At more than two seats the player who has lost has left, and their cards with them (CR 800.4a).
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(game.Players.Count > 2 ? 0 : n - 1);
        game.CheckStateBasedActions();
        game.Alice.HasLost.Should().BeTrue($"{name}'s controller drew from a library with no cards (CR 704.5b)");
        game.Bob.HasLost.Should().BeFalse();
    }
}
