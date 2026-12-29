using FluentAssertions;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(ReanimationAuraFamily.FamilyName, EnchantedUpkeepUntapFamily.FamilyName, EnchantedPtAndUntapRestrictionFamily.FamilyName)]
[CatalogOwner(6446, "family:" + ReanimationAuraFamily.FamilyName, "family:" + EnchantedUpkeepUntapFamily.FamilyName,
    "family:" + EnchantedPtAndUntapRestrictionFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ReanimationAuraCardGames
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame => new CardLineGame((name, lines) => lines[0].Reading.Family switch
    {
        EnchantedPtAndUntapRestrictionFamily.FamilyName => PlayStaticLine(name, skipUntap: true),
        EnchantedUpkeepUntapFamily.FamilyName => PlayPaymentLine(name),
        _ => Play(name, 2, whole: false),
    });

    internal static bool Selects(CardEntity card) => Reanimates(card)
        || CreatureAuraEnchantGame.HasOrdinaryDefinition(card) && PrintedLines.Of(card).Any(line => AttachedChange(line.Text).Success);

    internal static bool Reanimates(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities.Any(
            ability => ability is TriggeredAbilityDef { Effect: EffectDef.ReanimateAndAttach { TargetSlot: null } }) == true;

    public static TheoryData<string> Cards() => FamilyRegistry.LineFamily(ReanimationAuraFamily.FamilyName).Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [SecondEffectCase]
    public async Task EveryLinePlaysAtTwoAndFourSeats(string card)
    {
        await Play(card, 2);
        await Play(card, 4);
    }

    private static TestGame TableFor(int seats)
    {
        string[] commander = ["Lathliss, Dragon Queen"];
        return Table.New(deck: ["Mountain", "Mountain"], atLeast: seats,
            commanders: [commander, commander, commander, commander]);
    }

    internal static async Task PlayEnchantLine(string card)
    {
        using var game = TableFor(2);
        var you = game.Alice;
        var aura = (Permanent)game.Place(you, card, ZoneType.Hand);
        var host = game.Place(game.Players[^1], "Grizzly Bears", ZoneType.Graveyard);
        aura.Abilities.OfType<KeywordAbility>().Should().Contain(ability =>
            ability.Keyword == "Enchant creature card in a graveyard");
        game.AddMana(you, "BB");
        (await game.CastAsync(you, aura, host)).Should().BeTrue();
        await game.ResolveAsync();
        aura.Enchanted.Should().BeSameAs(host);
    }

    private static Creature AttachToBattlefieldHost(TestGame game, string card)
    {
        // Arrange the attachment that the entry instruction would establish, so this line's proof stands on its own.
        var host = (Creature)game.Place(game.Players[^1], "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, card);
        aura.LiveState.EnchantOnly = TrackedObject.Of(host);
        aura.AttachAura(host);
        host.Tap();
        return host;
    }

    private static Match AttachedChange(string text) => Regex.Match(text,
        @"^Enchanted creature gets ([+-]\d+)/([+-]\d+) and doesn't untap during its controller's untap step\.$",
        RegexOptions.CultureInvariant);

    internal static async Task PlayStaticLine(string card, bool skipUntap = false, int seats = 2)
    {
        using var game = TableFor(seats);
        var host = AttachToBattlefieldHost(game, card);
        if (skipUntap)
        {
            var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(card)!)
                .Select(line => AttachedChange(line.Text)).Single(match => match.Success);
            host.Power.Should().Be(2 + int.Parse(printed.Groups[1].Value, CultureInfo.InvariantCulture));
            host.Toughness.Should().Be(2 + int.Parse(printed.Groups[2].Value, CultureInfo.InvariantCulture));
        }
        else
        {
            host.Power.Should().Be(1);
            host.Toughness.Should().Be(2);
        }
        if (!skipUntap) return;
        game.Script(host.Controller!).QueueYesNo(false);
        await game.RunTurnAsync(host.Controller!);
        host.IsTapped.Should().BeTrue();
    }

    private static async Task PlayPaymentLine(string card)
    {
        using var game = TableFor(2);
        var host = AttachToBattlefieldHost(game, card);
        var payer = host.Controller!;
        game.Script(payer).QueueYesNo(true);
        game.SetTurn(payer);
        game.Script(payer).QueuePriorityAt(StepStateType.Upkeep, _ => { game.AddMana(payer, "BB"); return PriorityAction.Pass; });
        await game.BeginStepAsync(StepStateType.Upkeep);
        host.IsTapped.Should().BeFalse();
    }

    internal static async Task Play(string card, int seats, bool whole = true)
    {
        var dance = card == "Dance of the Dead";
        using var game = TableFor(seats);
        CardPlayability.RefusedIn([card], EmbeddedCardRepository.Shared, game.Players.Count).Should().BeEmpty();
        var you = game.Alice;
        var other = game.Players[^1];
        var creature = (Creature)game.Place(other, "Grizzly Bears", ZoneType.Graveyard);
        var aura = (Permanent)game.Place(you, card, ZoneType.Hand);
        game.Place(you, "Glorious Anthem");
        game.AddMana(you, "BB");

        (await game.CastAsync(you, aura, creature)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Controller.Should().BeSameAs(you);
        creature.IsTapped.Should().Be(dance);
        aura.Enchanted.Should().BeSameAs(creature);
        if (whole)
        {
            creature.Power.Should().Be(dance ? 4 : 2);
            creature.Toughness.Should().Be(dance ? 4 : 3);
        }
        creature.ChangeController(other);

        if (whole && dance)
        {
            var asked = 0;
            game.Script(other).OtherDeclarativeYesNoAnswer = _ => ++asked == 2;
            game.Script(other).QueuePriorityAt(StepStateType.Upkeep, _ => { game.AddMana(other, "BB"); return PriorityAction.Pass; });
            await game.RunTurnAsync(other);
            asked.Should().Be(1);
            creature.IsTapped.Should().BeTrue("the untap step skipped the creature and its controller declined");
            game.SetTurn(other);
            game.Script(other).QueuePriorityAt(StepStateType.Upkeep, _ => { game.AddMana(other, "BB"); return PriorityAction.Pass; });
            await game.BeginStepAsync(StepStateType.Upkeep);
            asked.Should().Be(2);
            creature.IsTapped.Should().BeFalse();
        }

        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.Leave(aura, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Graveyard);
        sacrifices.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(other);
    }

    [Theory]
    [InlineData("Animate Dead", false)]
    [InlineData("Animate Dead", true)]
    [InlineData("Dance of the Dead", false)]
    [InlineData("Dance of the Dead", true)]
    public async Task BothBotsPickTheStrongerCreatureAcrossPublicGraveyards(string card, bool desktop)
    {
        using var game = new TestGame(alice: new(Deck: ["Swamp"]), carol: new(), dave: new());
        var you = game.Alice;
        var smaller = game.Place(card == "Dance of the Dead" ? game.Bob : you, "Grizzly Bears", ZoneType.Graveyard);
        var larger = game.Place(game.Players[3], "Colossal Dreadmaw", ZoneType.Graveyard);
        var aura = (Permanent)game.Place(you, card, ZoneType.Hand);
        game.Place(you, "Swamp");
        game.Place(you, "Swamp");
        game.SetAgent(you, desktop ? BotSeat.Create(you, "Reanimation fixture", seed: 62) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        aura.Enchanted.Should().BeSameAs(larger);
        larger.IsPresentOnBattlefield.Should().BeTrue();
        smaller.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsPayToUntapACreatureTheyControlWhoeverControlsTheAura(bool desktop, bool stolen)
    {
        using var game = new TestGame(alice: new(Deck: ["Swamp"]), bob: new(Deck: ["Swamp"]));
        var creature = AttachToBattlefieldHost(game, "Dance of the Dead");
        var payer = stolen ? game.Bob : game.Alice;
        creature.ChangeController(payer);
        game.Place(payer, "Swamp");
        game.Place(payer, "Swamp");
        game.SetAgent(payer, desktop ? BotSeat.Create(payer, "Upkeep fixture", seed: 62) : new HeuristicBotAgent());
        game.SetTurn(payer);

        await game.BeginStepAsync(StepStateType.Upkeep);

        creature.IsTapped.Should().BeFalse("the creature is its controller's gain, whoever controls the ability (CR 118.12, 603.3a)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheBotsReadTheReanimationInstructionWithoutAllocating(int candidates)
    {
        using var game = new TestGame();
        var aura = game.Place(game.Alice, "Animate Dead", ZoneType.Hand);
        for (var i = 0; i < candidates; i++)
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var resolve = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, game.Services)!;
        var request = Assert.Single(resolve(aura, game.Alice, game.Services.Stack)!.TargetRequests);
        request.CandidatesIn(game.Context(game.Alice)).Should().HaveCount(candidates);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        EffectDef.ReturnFromGraveyard? read = null;

        var bytes = AllocationMeasurement.MeasureBytes(() => { read = GraveyardReturnPolicy.ForTarget(request); });

        read.Should().NotBeNull();
        bytes.RequireClean().Should().Be(0);
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount).Should().Be(before);
    }

    [Fact]
    public async Task TheTargetedParagraphBecomesAnAuraOnlyWhenItResolves()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Necromancy")!;
        var family = new ReanimationAuraFamily();
        var reading = Assert.Single(PrintedLines.Of(row).Select(line => family.Read(row, line)).OfType<LineReading>());
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        using var game = new TestGame();
        var ownCreature = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var creature = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Swamp", ZoneType.Graveyard);
        var definition = CardDefinition.Enchantment("Targeted reanimation fixture", "{2}{B}").WithAbility(frame).Build();
        var source = (Enchantment)DefinitionBuild.Build(definition, game.Alice);
        TargetEvaluator.Candidates(frame.Targets[0], game.Context(game.Alice), new TargetChooser(game.Alice, source))
            .Should().BeEquivalentTo(new[] { ownCreature, creature });
        game.Enter(game.Alice, source);
        source.IsAura.Should().BeFalse();
        game.Script(game.Alice).QueueTargets([creature]);

        await game.ResolveAsync();

        source.IsAura.Should().BeTrue();
        source.Enchanted.Should().BeSameAs(creature);
        game.Leave(source, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Graveyard);
    }
}
