using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FixedCreatureTokenSpellFamily.FamilyName)]
public sealed partial class FixedCreatureTokenSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new FixedCreatureTokenSpellInAGameTests().EachCompiledSpellCreatesThePrintedTokenCohort(name));

    private static readonly IReadOnlyDictionary<string, string> Costs = new Dictionary<string, string>
    {
        ["Acorn Harvest"] = "3G",
        ["Advent of the Wurm"] = "1GGW",
        ["Allied Reinforcements"] = "3W",
        ["Beast Attack"] = "2GGG",
        ["Bestial Incursion"] = "3G",
        ["Borough Backup"] = "4W",
        ["Brightcap Badger // Fungus Frolic"] = "2G",
        ["Call of the Conclave"] = "GW",
        ["Call the Cavalry"] = "3W",
        ["Call to the Feast"] = "2WB",
        ["Captain's Call"] = "3W",
        ["Chatter of the Squirrel"] = "G",
        ["Crush of Wurms"] = "6GGG",
        ["Dragon Fodder"] = "1R",
        ["Elemental Masterpiece"] = "5UR",
        ["Elemental Summoning"] = "3UU",
        ["Elephant Ambush"] = "2GG",
        ["Feral Incarnation"] = "8G",
        ["Flurry of Horns"] = "4R",
        ["Goblin Rally"] = "3RR",
        ["Hive Stirrings"] = "2W",
        ["Hop to It"] = "2W",
        ["Hordeling Outburst"] = "1RR",
        ["Icatian Town"] = "5W",
        ["Inkling Summoning"] = "1WB",
        ["Join the Ranks"] = "3W",
        ["Knight Watch"] = "4W",
        ["Krenko's Command"] = "1R",
        ["Mass Production"] = "5W",
        ["Master's Call"] = "2W",
        ["Midnight Haunting"] = "2W",
        ["Migratory Route"] = "3WU",
        ["Queen's Commission"] = "2W",
        ["Raise the Alarm"] = "1W",
        ["Ral's Reinforcements"] = "1R",
        ["Release the Dogs"] = "3W",
        ["Revel of the Fallen God"] = "3RRGG",
        ["Roar of the Wurm"] = "6G",
        ["Scatter the Seeds"] = "3GG",
        ["Servo Exhibition"] = "1W",
        ["Spectral Procession"] = "WWW",
        ["Spirit Summoning"] = "1RR",
        ["Spore Swarm"] = "3G",
        ["Sprout"] = "G",
        ["Sram's Expertise"] = "2WW",
        ["Sworn Companions"] = "2W",
        ["Take Up Arms"] = "4W",
        ["Talrand's Invocation"] = "2UU",
        ["Triplicate Spirits"] = "4WW",
    };

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is { HasFusableSpellFaces: true }
        || Costs.ContainsKey(card.Name) || NoManaCostWithSuspend(card)
        || SpellParagraphsInAGameTests.CreatesQuotedLandfallTokenAfterDamage(card.Name)
        || SpellParagraphsInAGameTests.CreatesKnightsThenGrantsIndestructible(card.Name)
        || SpellParagraphsInAGameTests.CreatesTokensBeforeLooking(card)
        || ComposesTokensWithAnInstruction(card)
        || SelfCyclesEventGame.HasTypedFrame(card)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => StormKeywordProofTests.ReadsStorm(card, line)
            || ReboundKeywordProofTests.ReadsRebound(card, line))
        || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Spell?.Effect
            is EffectDef.CreateCreatureTokens { Fate: not null } or EffectDef.CreateCreatureTokens { Abilities: [QuotedAbilityDef] }
        || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0] is { } front && CastWayDef.RequiredOf(front) is not null
        || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0] is { Spell.Effect: EffectDef.CreateCreatureTokens } priceFace
            && OptionalCastPriceDef.Of(priceFace) is not null
        || CreatesTokensWithAnotherAbility(card)
        || card.Layout == "adventure" && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is
            [_, { Spell.Effect: EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities.Count: 0 } }];

    // A spell of several paragraphs that creates tokens in one of them is played whole, each paragraph in order (CR 608.2c).
    private static bool ComposesTokensWithAnInstruction(CardEntity card) => SpellParagraphsInAGameTests.Composes(card.Name)
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Spell?.Effect is EffectDef.Instructions spell
        && spell.Steps.Any(step => step is EffectDef.CreateCreatureTokens);

    private static bool CreatesTokensWithAnotherAbility(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0] is
            { Spell.Effect: EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities.Count: 0 } tokens } face
        && (face.Abilities.Any(ability => ability is FlashbackDef or ZoneKeywordDef or AlternativeCastPriceDef or EscapeDef
                or CastWayDef { From: ZoneType.Graveyard }
                or ActivatedAbilityDef { ActivatedFrom: ZoneType.Hand }
                or ActivatedAbilityDef { ActivatedFrom: ZoneType.Graveyard, Effect: EffectDef.ReturnFromGraveyard })
            || tokens.Keywords.Contains("Prowess", StringComparer.OrdinalIgnoreCase));

    private static bool NoManaCostWithSuspend(CardEntity card) =>
        string.IsNullOrEmpty(card.ManaCost) && SuspendDefinitionsInAGameTests.Selects(card);

    public static TheoryData<string> Names() => new(Costs.Keys
        .Union(FamilyRegistry.Reader<FixedCreatureTokenSpellFamily>().PlayedCards()));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Names))]
    public async Task EachCompiledSpellCreatesThePrintedTokenCohort(string name)
    {
        // A card whose paragraphs make one spell is played whole: each line in its printed order (CR 608.2c).
        if (SpellParagraphsInAGameTests.Composes(name))
        {
            await new SpellParagraphsInAGameTests().EveryPrintedLineHasItsEffect_InPrintedOrder(name, 2);
            return;
        }

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new FixedCreatureTokenSpellFamily();
        var printed = Assert.Single(PrintedLines.Of(row).Skip(1), line => family.Read(row, line) is not null);
        var face = FaceCast.Printing(row, printed);
        var reading = Assert.IsType<LineReading>(family.Read(row, printed));
        LineText.Prints(family.TryRender(reading)!, printed.RecordText, row).Should().BeTrue();
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        NamedCardFactory.DefinitionOf(name)!.Faces[face.IsInset || face.Half == Majik.Core.Game.SplitCardCast.Half.Right ? 1 : 0].Spell.Should().Be(family.DefineSpell(reading));

        if (NoManaCostWithSuspend(row))
        {
            var cohort = PrintedTokens(LineText.Bare(printed.Text));
            await SuspendDefinitionsInAGameTests.Play(name, 4, table =>
                cohort.Compare(table.Alice, table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken),
                    cohort.Count));
            return;
        }

        using var game = Table.New();
        var spell = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row);
        game.AddMana(game.Alice, Costs.GetValueOrDefault(name) ?? FaceCast.PoolMana(face.ManaCost));
        (await game.ActAsync(game.Alice, face.Cast(spell))).Should().BeTrue();
        Tokens(game).Should().BeEmpty();
        await game.ResolveAsync();

        var words = LineText.Bare(printed.Text);
        if (QuotedTokenEvidence.Read(SliceInfo.Lower(words)) is { } quoted)
        {
            quoted.Check(game.Alice, Tokens(game), quoted.Token.Count);
            return;
        }
        var split = words.IndexOf(". ", StringComparison.Ordinal);
        var expected = PrintedTokens(split < 0 ? words : words[..(split + 1)]);
        var tokens = Tokens(game);
        expected.Compare(game.Alice, tokens, expected.Count);
        if (expected.Keywords.Contains("prowess"))
        {
            await ScenarioKit.Cast(game, game.Alice, "Mishra's Bauble", "");
            await game.ResolveAsync();
            tokens.Should().OnlyContain(token => token.GetEffectivePower() == expected.Power + 1
                && token.GetEffectiveToughness() == expected.Toughness + 1);
        }
        if (split >= 0)
        {
            var fate = words[(split + 2)..];
            var moves = game.Record<CardMovedEvent>();
            await game.BeginStepAsync(fate.EndsWith("at end of combat.", StringComparison.Ordinal)
                ? StepStateType.EndOfCombat : StepStateType.End);
            Tokens(game).Should().BeEmpty();
            foreach (var token in tokens)
                moves.Should().Contain(move => move.Card == token && move.ToZone ==
                    (fate.StartsWith("Sacrifice ", StringComparison.Ordinal) ? ZoneType.Graveyard : ZoneType.Exile));
        }
        // CR 716.3d: a resolved Adventure is exiled.
        spell.Zone.Should().Be(face.IsInset ? ZoneType.Exile : ReboundKeywordProofTests.HandCastDestination(row));
        if (FlashbackOracleParser.TryParse(row.OracleText) is { UnsupportedCost: null } flashback)
        {
            await FlashbackCreatesTheSameTokens(row, flashback, expected, countered: false);
            await FlashbackCreatesTheSameTokens(row, flashback, expected, countered: true);
        }
    }

    // CR 302.6, 702.34a: tapping creatures as part of a cast is not activating
    // their own tap abilities. Flashback exiles the card even if countered.
    private static async Task FlashbackCreatesTheSameTokens(CardEntity row, FlashbackDescriptor flashback,
        PrintedCohort expected, bool countered)
    {
        using var game = Table.New();
        var you = game.Alice;
        var card = (Card)game.Place(you, row.Name, ZoneType.Graveyard);
        var fodder = FlashbackProof.Provide(game, you, flashback.Parts);
        foreach (var creature in fodder) creature.HasSummoningSickness = true;
        if (fodder.Count > 0) game.Script(you).QueueChoice(_ => [.. fodder]);
        var mana = KeywordLines.Mana(flashback.ManaCost.ToBraceString());
        KeywordLines.Give(game, you, mana);
        var cast = new PriorityAction.CastSpell(card, [], AlternativeCost: new FlashbackAlternativeCost(flashback.ManaCost));

        (await game.ActAsync(you, cast)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        if (flashback.Parts.OfType<CostDef.TapPermanents>().Any())
            fodder.Should().OnlyContain(creature => creature.IsTapped && creature.HasSummoningSickness);
        Tokens(game).Should().BeEmpty("the token instruction has not resolved");

        if (countered) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        expected.Compare(you, Tokens(game), countered ? 0 : expected.Count);
        card.Zone.Should().Be(ZoneType.Exile);
        (await game.ActAsync(you, cast)).Should().BeFalse("the exiled card cannot be flashed back again");
    }

    [Theory]
    [InlineData("Raise the Alarm")]
    [InlineData("Spectral Procession")]
    [InlineData("Release the Dogs")]
    [InlineData("Mass Production")]
    [InlineData("Call to the Feast")]
    [InlineData("Allied Reinforcements")]
    public async Task CopiesHaveTheirOwnControllerAndReplacementAwareEntryBatch(string name)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var copier = game.Players[^1];
        await ScenarioKit.PutReplacement(game, copier, "Doubling Season");
        var batches = game.Record<CardsMovedTogetherEvent>();
        var casts = game.Record<SpellCastEvent>();

        await ScenarioKit.CastAndCopy(game, game.Alice, copier, name, Costs[name]);

        var tokens = Tokens(game);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var expected = PrintedTokens(Assert.Single(PrintedLines.Of(row).Skip(1)).RecordText);
        expected.Compare(game.Alice, tokens.Where(token => token.Controller == game.Alice), expected.Count);
        expected.Compare(copier, tokens.Where(token => token.Controller == copier), 2 * expected.Count);
        tokens.Should().HaveCount(3 * expected.Count);
        batches.Select(batch => batch.Moves.Moves.Count(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true })).Where(count => count > 0)
            .Should().Equal(2 * expected.Count, expected.Count);
        casts.Count(e => e.Spell.Card.Name == name).Should().Be(1);
    }

    [Theory]
    [InlineData("WWW", 3, 0)]
    [InlineData("2WW", 2, 2)]
    [InlineData("4W", 1, 4)]
    [InlineData("6", 0, 6)]
    public async Task SpectralProcessionSpendsTheActualAnnouncedHybridAlternatives(string mana, int white, int colorless)
    {
        using var game = new TestGame();
        const string name = "Spectral Procession";
        var card = await ScenarioKit.Cast(game, game.Alice, name, mana);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, spell.Card);
        Assert.Equal(6, card.ManaCostValue.TotalValue);
        Assert.Equal(white + colorless, spell.ManaSpent.Units.Count);
        Assert.Equal(white, spell.ManaSpent.Units.Count(unit => unit.Color == ManaColor.White));
        Assert.Equal(colorless, spell.ManaSpent.Units.Count(unit => unit.Color == ManaColor.Colorless));
        Assert.Empty(game.Alice.ManaPool.Units);
        await game.ResolveAsync();
        PrintedTokens("Create three 1/1 white Spirit creature tokens with flying.").Compare(game.Alice, Tokens(game), 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AllCompleteRecordsPassProductionAdmission(int seats) =>
        CardPlayability.RefusedIn(Costs.Keys, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    private static PrintedCohort PrintedTokens(string text) => PrintedCohort.Read(text);

    private static Permanent[] Tokens(TestGame game) => game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards())
        .OfType<Permanent>().Where(permanent => permanent.IsToken).ToArray();

    /// <summary>What the printed words promise (CR 111.3, 111.4), read independently of the effect reader and of the
    /// token creation path.</summary>
    internal sealed partial record PrintedCohort(int Count, int Power, int Toughness, ManaColor[] Colors, CardSubtype[] Subtypes,
        CardType? Extra, string[] Keywords)
    {
        [GeneratedRegex(@"^Create (a|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve) (\d+)/(\d+) (colorless|(?:\w+ and )?\w+) ((?:[A-Z]\w+ )+)(artifact |enchantment |land )?creature tokens?(?: with ([a-z][a-z, ]*))?(?: named ([A-Z][A-Za-z' -]*))?\.$")]
        private static partial Regex Sentence();

        private string? Name { get; init; }

        internal static PrintedCohort Read(string text)
        {
            var match = Sentence().Match(text);
            match.Success.Should().BeTrue(text);
            return new(match.Groups[1].Value == "a" ? 1 : Array.IndexOf(KeywordActionLineFamily.Words, match.Groups[1].Value),
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
                match.Groups[4].Value == "colorless" ? []
                    : [.. match.Groups[4].Value.Split(" and ").Select(color => Enum.Parse<ManaColor>(color, ignoreCase: true))],
                [.. match.Groups[5].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<CardSubtype>)],
                match.Groups[6].Success ? Enum.Parse<CardType>(match.Groups[6].Value.Trim(), ignoreCase: true) : null,
                match.Groups[7].Success ? match.Groups[7].Value.Split([", and ", " and ", ", "], StringSplitOptions.None) : [])
            { Name = match.Groups[8].Success ? match.Groups[8].Value : null };
        }

        internal void Compare(Player creator, IEnumerable<Permanent> newPermanents, int expectedCount)
        {
            var created = newPermanents.ToArray();
            created.Should().HaveCount(expectedCount);
            foreach (var token in created)
            {
                token.IsToken.Should().BeTrue();
                token.Name.Should().Be(Name ?? $"{string.Join(' ', Subtypes)} Token", "CR 111.4: use the explicit or default name");
                token.Supertypes.Should().NotContain(CardSupertype.Legendary);
                token.Controller.Should().BeSameAs(creator);
                token.Owner.Should().BeSameAs(creator);
                CurrentCharacteristics.Types(token).Should().BeEquivalentTo(Extra is { } extra
                    ? [extra, CardType.Creature] : new[] { CardType.Creature });
                token.GetEffectiveSubtypes().Should().Equal(Subtypes);
                token.GetEffectiveColors().Should().BeEquivalentTo(Colors);
                token.GetEffectivePower().Should().Be(Power);
                token.GetEffectiveToughness().Should().Be(Toughness);
                foreach (var keyword in new[] { "flying", "trample", "haste", "vigilance", "lifelink", "prowess" })
                    token.HasEffectiveKeyword(keyword).Should().Be(Keywords.Contains(keyword), keyword);
            }
        }
    }
}
