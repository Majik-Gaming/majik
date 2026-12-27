using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupFlashbackInAGameTests
{
    internal const string Tax = "Sphere of Resistance";
    internal const string Lantern = "Soul-Guide Lantern";
    internal const string Instant = "Revitalize";
    internal const string Lier = StaticFlashbackGrantInAGameTests.Lier;
    internal const string Restriction = "Hope of Ghirapur";

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task WholeCardPaysTaxesOnBothPrintedLines(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Enter(game.Bob, Tax);
        var past = game.Place(you, Past, ZoneType.Hand);
        var first = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{4}{R}");
        Assert.True(await game.CastAsync(you, past));
        await game.ResolveAsync();

        game.AddMana(you, "{1}{W}");
        Assert.Empty(Offers(game, you, first));
        game.AddMana(you, "{1}");
        await CastFromGraveyard(game, you, first, FlashbackOrigin.TemporaryMana);
        Assert.Equal(23, you.LifeTotal);

        var later = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{5}{R}");
        Assert.Empty(Offers(game, you, later));
        await CastFromGraveyard(game, you, past, FlashbackOrigin.Printed);
        game.AddMana(you, "{2}{W}");
        await CastFromGraveyard(game, you, later, FlashbackOrigin.TemporaryMana);
        Assert.Equal(26, you.LifeTotal);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task RemovingTheGraveyardInResponseLeavesNothingToGrant(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players.Last();
        var lantern = game.Place(foe, Lantern);
        var instant = game.Place(you, Instant, ZoneType.Graveyard);
        await CastPast(game);
        var exile = Assert.Single(lantern.Abilities.OfType<IActivatedAbility>(),
            ability => !ability.Costs.OfType<ManaCostCost>().Any());
        Assert.True(await game.ActivateAsync(foe, exile));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, instant.Zone);
        game.Services.Zones.MoveCard(instant, ZoneType.Exile, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        Assert.Empty(Offers(game, you, instant));
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task CleanupLeavesPrintedAndLiveFlashback(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var lier = game.Enter(you, Lier);
        var card = game.Place(you, "Think Twice", ZoneType.Graveyard);
        var other = game.Place(you, Instant, ZoneType.Graveyard);
        await CastPast(game);
        await game.ResolveAsync();
        game.AddMana(you, "{2}{U}");
        Assert.Equal([FlashbackOrigin.Printed, FlashbackOrigin.TemporaryMana], Origins(game, you, card));

        await game.RunTurnAsync(you);
        game.SetTurn(you);
        game.AddMana(you, "{3}{U}{W}");
        Assert.Equal([FlashbackOrigin.Printed, FlashbackOrigin.Static], Origins(game, you, card));
        await CastFromGraveyard(game, you, other, FlashbackOrigin.Static);
        game.Leave(lier, ZoneType.Exile);
        await CastFromGraveyard(game, you, card, FlashbackOrigin.Printed);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ARestrictionStillBlocksUseOfTheGrant(int seats)
    {
        using var game = NewGame(seats);
        var foe = game.Alice;
        var you = game.Players.Last();
        var hope = (Permanent)game.Place(foe, Restriction);
        hope.ClearSummoningSickness();
        game.Script(foe).QueueAttackers(new CombatPlan([new(hope, you)]));
        await game.RunTurnAsync(foe, 1);
        Assert.Equal(19, you.LifeTotal);
        game.SetTurn(foe, StepStateType.PostCombatMain);

        var instant = game.Place(you, Instant, ZoneType.Graveyard);
        await CastPast(game);
        game.AddMana(you, "{U}{U}");
        var copy = game.Place(you, "Twincast", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, copy, game.Services.Stack.Top!));
        await game.ResolveAsync();
        game.AddMana(you, "{1}{W}");
        Assert.Single(Offers(game, you, instant));
        Assert.True(await game.ActivateAsync(foe, Assert.Single(hope.Abilities.OfType<IActivatedAbility>()), you));
        await game.ResolveAsync();
        Assert.Empty(Offers(game, you, instant));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ThePrintedWillModeRunsAsAChosenModeBesideACostIncrease(int seats)
    {
        var will = EmbeddedCardRepository.Shared.GetByName("Will of the Jeskai")!;
        var words = will.OracleText!.Split('\n').Single(line => line.StartsWith("• Each instant and sorcery", StringComparison.Ordinal))[2..];
        var read = OneLineSpell.ReadWithFamily(words[..^1], will);
        Assert.NotNull(read);
        Assert.Equal(InstructionSpellFamily.FamilyName, read.Value.Family.Name);
        var flashback = EffectDef.Modal.CreateMode(read.Value.Spell.Targets, read.Value.Spell.Effect, will.Name);
        Assert.Equal(words, flashback.Text);
        var draw = EffectDef.Modal.CreateMode(default, new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var fixture = CardDefinition.Sorcery("Modal flashback fixture", will.ManaCost!)
            .Spell(static _ => { }, new EffectDef.Modal(1, 1, Seq.Of(draw, flashback))).Build();

        using var game = NewGame(seats);
        var you = game.Alice;
        var spell = game.Place(you, DefinitionBuild.Build(fixture, you), ZoneType.Hand);
        var instant = game.Place(you, Instant, ZoneType.Graveyard);
        game.Enter(game.Bob, Tax);
        game.AddMana(you, will.ManaCost!);
        game.AddMana(you, "{1}");
        game.Script(you).QueueMode(1);
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Empty(you.Zones.Hand.CardsView);
        game.AddMana(you, "{2}{W}");
        await CastFromGraveyard(game, you, instant, FlashbackOrigin.TemporaryMana);
    }

    private static TestGame NewGame(int seats) => Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);

    private static async Task<Card> CastPast(TestGame game)
    {
        var you = game.Alice;
        var past = game.Place(you, Past, ZoneType.Hand);
        game.AddMana(you, "{3}{R}");
        Assert.True(await game.CastAsync(you, past));
        return past;
    }

    private static FlashbackOrigin[] Origins(TestGame game, Player player, Card card) =>
        Offers(game, player, card).Select(offer => Assert.IsType<FlashbackAlternativeCost>(offer.AlternativeCost).Origin).ToArray();

    private static async Task CastFromGraveyard(TestGame game, Player you, Card card, FlashbackOrigin origin)
    {
        var offered = Assert.Single(Offers(game, you, card),
            cast => cast.AlternativeCost is FlashbackAlternativeCost cost && cost.Origin == origin);
        Assert.True(await game.ActAsync(you, offered));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
    }
}
