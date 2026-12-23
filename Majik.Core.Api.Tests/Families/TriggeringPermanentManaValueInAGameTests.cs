using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Equal or lesser mana value": the bound read off the permanent that entered (CR 202.3, 608.2h), on a
/// hand-built frame. Kodama of the East Tree's own games are in <see cref="NotPutWithHandEntryInAGameTests"/>.</summary>
public sealed class TriggeringPermanentManaValueInAGameTests
{
    // K7, CR 608.2h, 708.2a. The entrant is gone as the ability resolves: the bound is its last mana value.
    [Theory]
    [InlineData("plain", new[] { "Forest", "Grizzly Bears" })]
    [InlineData("copy", new[] { "Forest", "Grizzly Bears", "Hill Giant", "Craw Wurm" })]
    [InlineData("face-down", new[] { "Forest" })]
    public async Task ADeadEntrantGivesItsLastManaValue(string entrant, string[] expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        Source(game);
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Hill Giant", "Craw Wurm", "Verdant Force" })
            game.Place(game.Alice, name, ZoneType.Hand);
        var offers = Offers(game, _ => null);
        Card arrived;
        if (entrant == "plain") arrived = game.Enter(game.Alice, "Runeclaw Bear");
        else
        {
            using var scope = game.Game.EnterScope();
            arrived = entrant == "copy"
                ? TokenFactory.CreateCopies(wurm, game.Alice, 1, game.Services.Zones).Single()
                : ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        }
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        ScenarioKit.Leave(game, arrived);

        await game.ResolveAsync();

        offers.Should().ContainSingle();
        offers[0].Select(card => card.Name).Should().BeEquivalentTo(expected);
    }

    // K8. The value is read as the ability resolves: the entrant has become a copy of a four-drop.
    [Fact]
    public async Task ThePermanentsManaValueIsReadOnResolution()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        Source(game);
        var card = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var offers = Offers(game, options => options[0]);
        var bear = (Permanent)game.Enter(game.Alice, "Runeclaw Bear");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        CopyEffects.RegisterCopy(game.Services.Effects, bear, giant);

        await game.ResolveAsync();

        offers.Should().ContainSingle();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    // K9, CR 202.3e, 202.3b. X counts as zero, and a transformed permanent counts its front face's cost.
    [Fact]
    public async Task AnXCostAndATransformedPermanentCountTheirPrintedCost()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        Source(game);
        game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var offers = Offers(game, _ => null, times: 2);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var serpent = game.Place(game.Alice, "Stonecoil Serpent", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Alice, serpent, 5, "GGGGG");
        await game.ResolveAsync();

        offers.Should().ContainSingle();
        offers[0].Select(card => card.Name).Should().BeEquivalentTo(["Forest"]);

        var delver = (Permanent)game.Enter(game.Alice, "Delver of Secrets // Insectile Aberration");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();
        delver.Name.Should().Be("Insectile Aberration");
        await game.ResolveAsync();

        offers.Should().HaveCount(2);
        offers[1].Select(card => card.Name).Should().BeEquivalentTo(["Forest", "Elvish Mystic"]);
    }

    // CR 708.8, 608.2h. A face-down permanent turned face up before the ability resolves is the same permanent: its mana
    // value and its power are the card's, also once it has died.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APermanentTurnedFaceUpCountsAsTheCardItIs(bool dies)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        Source(game);
        var gains = new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Any, Another: true),
            new EffectDef.GainLife(new QuantityDef.TriggeringCreaturePower()));
        game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Healer", "", 6, 6).WithAbility(gains).Build(), game.Alice));
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Craw Wurm", "Verdant Force" })
            game.Place(game.Alice, name, ZoneType.Hand);
        var offers = Offers(game, _ => null);
        var life = game.Alice.LifeTotal;
        foreach (var other in game.Alice.Zones.Library.GetCards().ToArray())
            game.Services.Zones.MoveCard(other, ZoneType.Library, ZoneType.Exile);
        var wurm = game.Place(game.Alice, "Craw Wurm", ZoneType.Library);
        Permanent arrived;
        using (game.Game.EnterScope()) arrived = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        SeatCardView.RepresentedCard(arrived).Should().BeSameAs(wurm);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        using (game.Game.EnterScope()) arrived.TryTurnFaceUp(game.Services.Zones).Should().BeSameAs(wurm);
        if (dies) ScenarioKit.Leave(game, wurm);

        await game.ResolveAsync();

        offers.Should().ContainSingle();
        offers[0].Select(card => card.Name).Should().BeEquivalentTo(["Forest", "Grizzly Bears", "Craw Wurm"]);
        game.Alice.LifeTotal.Should().Be(life + 6);
    }

    private static void Source(TestGame game)
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Any, Another: true),
            new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringPermanentManaValue()));
        var definition = CardDefinition.Creature("Fixture Source", "", 6, 6).WithAbility(frame).Build();
        game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
    }

    private static List<IReadOnlyList<ICard>> Offers(TestGame game, Func<IReadOnlyList<ICard>, ICard?> pick, int times = 1)
    {
        var offers = new List<IReadOnlyList<ICard>>();
        for (var i = 0; i < times; i++)
            game.Script(game.Alice).QueueFromHand(options =>
            {
                offers.Add(options.ToArray());
                return pick(options);
            });
        return offers;
    }
}
