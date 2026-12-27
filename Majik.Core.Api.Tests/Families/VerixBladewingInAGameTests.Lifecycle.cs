using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using SpellOnStack = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class VerixBladewingInAGameTests
{
    private const string TokenLine = "When Verix Bladewing enters, if it was kicked, create Karox Bladewing, a legendary 4/4 red Dragon creature token with flying.";
    private const string UnconditionalTokenLine = "When Verix Bladewing enters, create Karox Bladewing, a legendary 4/4 red Dragon creature token with flying.";

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AStrictCommanderDeckCanCastVerixWithOrWithoutKicker(int seats, bool kicked)
    {
        const string commander = "Lathliss, Dragon Queen";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Verix], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Verix, 1), new("Mountain", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Verix, .. Enumerable.Repeat("Mountain", 98)], Commanders: [commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var source = Assert.IsAssignableFrom<Card>(caster.Zones.Library.CardsView.Single(card => card.Name == Verix));
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        Assert.Equal(ManaCost.Parse("{3}"), source.PrintedKickerCost);
        Assert.True(KickerAbilityDetector.HasKickerAbility(source));
        await Cast(game, caster, source, kicked);
        Assert.True(caster.ManaPool.IsEmpty);

        await ResolveTop(game);

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.True(Assert.IsAssignableFrom<Permanent>(source).HasEffectiveKeyword("Flying"));
        Assert.Equal(kicked, source.WasKicked);
        Assert.Equal(kicked ? 1 : 0, game.Services.Triggers.PendingCount);
        Assert.Empty(KaroxFor(caster));
        await game.ResolveAsync();

        if (kicked) VerifyKarox(Assert.Single(KaroxFor(caster)), caster);
        else Assert.Empty(KaroxFor(caster));
        foreach (var opponent in game.Players.Where(player => player != caster))
            Assert.Empty(KaroxFor(opponent));
    }

    [Fact]
    public async Task TheBasePriceDoesNotPayForKickerAndAnUnkickedRetryHasNoTrigger()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Verix, ZoneType.Hand);
        game.AddMana(game.Alice, "2RR");
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(source));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(source, [], AdditionalCosts: [kicker])));
        Assert.Equal(4, game.Alice.ManaPool.Total);
        Assert.Equal(ZoneType.Hand, source.Zone);
        Assert.False(source.WasKicked);
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.False(source.WasKicked);
        Assert.Empty(KaroxFor(game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothTheOriginalAndItsSpellCopyUseTheirOwnEntryAndController(bool kicked)
    {
        using var game = new TestGame(carol: new TestSeat(Deck: ["Forest"]));
        var verix = game.Place(game.Alice, Verix, ZoneType.Hand);
        var original = await Cast(game, game.Alice, verix, kicked);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Carol);
        var copy = Assert.IsType<SpellOnStack>(game.Services.Stack.Top);
        Assert.Equal(kicked, copy.WasKicked);
        Assert.Same(game.Carol, copy.Controller);

        await ResolveTop(game);

        var copiedVerix = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Carol.Zones.Battlefield.CardsView));
        Assert.True(copiedVerix.IsToken);
        Assert.NotEqual(verix.InstanceId, copiedVerix.InstanceId);
        Assert.Equal(kicked, copiedVerix.WasKicked);
        Assert.Equal(kicked ? 1 : 0, game.Services.Triggers.PendingCount);
        Assert.Same(original, game.Services.Stack.Top);
        await game.ResolveAsync();

        Assert.Same(game.Alice, verix.Controller);
        Assert.Empty(KaroxFor(game.Bob));
        if (kicked)
        {
            VerifyKarox(Assert.Single(KaroxFor(game.Alice)), game.Alice);
            VerifyKarox(Assert.Single(KaroxFor(game.Carol)), game.Carol);
        }
        else
        {
            Assert.Empty(KaroxFor(game.Alice));
            Assert.Empty(KaroxFor(game.Carol));
        }
    }

    [Fact]
    public async Task BlinkingTheSourceLeavesTheFirstFiringAndDoesNotTriggerAgain()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Verix, ZoneType.Hand);
        await Cast(game, game.Alice, source, kicked: true);
        await ResolveTop(game);
        var original = source.Ref;
        var first = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(original, first.SourceObject);
        await StackTriggers(game);

        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, blink, source));
        await ResolveTop(game);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.NotEqual(original, source.Ref);
        Assert.False(source.WasKicked);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        await game.ResolveAsync();

        VerifyKarox(Assert.Single(KaroxFor(game.Alice)), game.Alice);
    }

    [Fact]
    public async Task AnAlreadyKickedPermanentDoesNotLendItsKickerToABattlefieldCopy()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, Verix, ZoneType.Hand);
        await Cast(game, game.Alice, original, kicked: true);
        await game.ResolveAsync();
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones));
        Assert.True(copy.HasEffectiveKeyword("Flying"));
        Assert.False(copy.WasKicked);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        VerifyKarox(Assert.Single(KaroxFor(game.Alice)), game.Alice);
        Assert.Empty(KaroxFor(game.Bob));
    }

    [Fact]
    public async Task DoublingCreatesTwoLegendaryKaroxTokensAndTheLegendRuleKeepsOne()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var source = game.Place(game.Alice, Verix, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, game.Alice, source, kicked: true);
        await game.ResolveAsync();

        var entered = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Karox).ToArray();
        Assert.Equal(2, entered.Length);
        Assert.NotEqual(entered[0].Card.InstanceId, entered[1].Card.InstanceId);
        Assert.Single(moves, move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard && move.Card.Name == Karox);
        VerifyKarox(Assert.Single(KaroxFor(game.Alice)), game.Alice);
    }

    [Theory]
    [InlineData("Kicker—Sacrifice a creature.", TokenLine)]
    [InlineData("Multikicker {3}", TokenLine)]
    [InlineData("Kicker {3} and/or {U}", TokenLine)]
    [InlineData("Kicker {3}\nKicker {R}", TokenLine)]
    [InlineData("", TokenLine)]
    [InlineData("Kicker {3}", "When another Dragon enters, if it was kicked, create Karox Bladewing, a legendary 4/4 red Dragon creature token with flying.")]
    [InlineData("Kicker {3}", "When Verix Bladewing enters, if it was kicked, create Karox Bladewing, a 4/4 red Dragon creature token with flying.")]
    public void UnsupportedCostAndTriggerShapesRemainUnread(string kicker, string instruction)
    {
        var row = Row(kicker, instruction);
        Assert.Null(new KickedEntryTokenFamily().Read(row, instruction));
        Assert.Null(DefinitionGenerator.Generate(row).Card);
    }

    [Theory]
    [InlineData(UnconditionalTokenLine, false, true, 0)]
    [InlineData(UnconditionalTokenLine, true, true, 0)]
    [InlineData(TokenLine + " Draw a card.", false, false, 0)]
    [InlineData(TokenLine + " Draw a card.", true, true, 1)]
    public async Task SharedEntryReaderPlaysTheWholePrintedVariant(string instruction, bool kicked, bool createsToken, int draws)
    {
        var row = Row("Kicker {3}", instruction);
        Assert.Null(new KickedEntryTokenFamily().Read(row, instruction));
        var generated = DefinitionGenerator.Generate(row);
        Assert.Empty(generated.Refusals);
        var definition = Assert.IsType<GeneratedCard>(generated.Card).Definition;

        using var game = new TestGame(alice: new TestSeat(Deck: ["Mountain"]));
        var caster = game.Alice;
        var source = game.Place(caster, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(definition, caster)), ZoneType.Hand);
        await Cast(game, caster, source, kicked);
        await ResolveTop(game);
        Assert.Equal(createsToken ? 1 : 0, game.Services.Triggers.PendingCount);
        Assert.Empty(caster.Zones.Hand.CardsView);
        Assert.Empty(KaroxFor(caster));
        await game.ResolveAsync();

        if (createsToken) VerifyKarox(Assert.Single(KaroxFor(caster)), caster);
        else Assert.Empty(KaroxFor(caster));
        Assert.Empty(KaroxFor(game.Bob));
        Assert.Equal(draws, caster.Zones.Hand.Count);
        Assert.Equal(1 - draws, caster.Zones.Library.Count);
    }

    [Fact]
    public void QuotedKickerAndQuotedEntryCannotSupplyTheLink()
    {
        var family = new KickedEntryTokenFamily();
        var row = Row("Equipped creature has “Flying\nKicker {3}”", TokenLine);
        Assert.Null(family.Read(row, TokenLine));
        row = Row("Kicker {3}", $"Equipped creature has “Flying\n{TokenLine}\nTrample”");
        Assert.Null(family.Read(row, "Kicker {3}"));
        Assert.Null(family.Read(row, TokenLine));
    }

    private static CardEntity Row(string first, string last) => new()
    {
        Name = Verix, TypeLine = "Legendary Creature — Dragon", Layout = "normal",
        ManaCost = "{2}{R}{R}", Power = "4", Toughness = "4", OracleText = $"{first}\nFlying\n{last}",
    };

    private static async Task<SpellOnStack> Cast(TestGame game, Player caster, Card card, bool kicked)
    {
        game.AddMana(caster, kicked ? "5RR" : "2RR");
        IAdditionalCost[] costs = kicked ? [Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card))] : [];
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AdditionalCosts: costs)));
        var spell = Assert.IsType<SpellOnStack>(game.Services.Stack.Top);
        Assert.Equal(kicked, spell.WasKicked);
        Assert.Equal(kicked ? 1 : 0, spell.TimesKicked);
        return spell;
    }

    private static Task StackTriggers(TestGame game) =>
        game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());

    private static IEnumerable<Permanent> KaroxFor(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == Karox);

    private static void VerifyKarox(Permanent token, Player controller)
    {
        Assert.Same(controller, token.Controller);
        Assert.True(token.IsToken);
        Assert.True(token.HasEffectiveSupertype(CardSupertype.Legendary));
        Assert.True(CurrentCharacteristics.HasSubtype(token, CardSubtype.Dragon));
        Assert.True(token.HasEffectiveKeyword("Flying"));
        Assert.Equal((4, 4), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.Equal(ManaColor.Red, Assert.Single(CardColors.GetColors(token)));
    }
}
