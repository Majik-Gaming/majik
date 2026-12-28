using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTokenBatchesInAGameTests
{
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(100, 4)]
    public Task CrescendoCreatesTheBatchBeforeProtectingItsTeam(int x, int seats) => Crescendo(x, seats, doubleTokens: false);

    [Fact]
    public Task TheReplacementAdjustedBatchReceivesTheGrant() => Crescendo(2, 4, doubleTokens: true);

    [Fact]
    public async Task OneOrMoreSeesOneEntryAndEachEntryWatcherSeesFour()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        foreach (var together in new[] { true, false })
        {
            var trigger = new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), OneOrMore: together);
            var watch = CardDefinition.Enchantment(together ? "Batch watcher" : "Entry watcher", "{1}")
                .WithAbility(new TriggeredAbilityDef(trigger, new EffectDef.GainLife(QuantityDef.Of(together ? 10 : 1))))
                .Build();
            await game.EnterAsync(you, Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(watch, you)));
        }
        var life = you.LifeTotal;
        game.Script(you).QueueX(2);
        await ScenarioKit.Cast(game, you, "Grand Crescendo", "2WW");
        await game.ResolveAsync();
        Assert.Equal(life + 10 + 4, you.LifeTotal);
    }

    [Fact]
    public async Task CastingForFreeUsesZeroAndBlinkBreaksTheGrant()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var ally = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Grizzly Bears"));
        var card = game.Place(you, "Grand Crescendo", ZoneType.Exile);
        ExilePlayPermission.Grant(card, you, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(you, game.Players, you, 1).Single(cast => cast.Card == card).Cost;
        (await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: way))).Should().BeTrue();
        Assert.Equal(0, Assert.IsType<Spell>(game.Services.Stack.Top).ChosenX);
        await game.ResolveAsync();

        CombatAbilities.HasIndestructible(ally).Should().BeTrue();
        you.Zones.Battlefield.CardsView.OfType<Permanent>().Should().NotContain(permanent => permanent.IsToken);
        await ScenarioKit.Cast(game, you, "Cloudshift", "W", ally);
        await game.ResolveAsync();
        CombatAbilities.HasIndestructible(ally).Should().BeFalse();
    }

    private static async Task Crescendo(int x, int seats, bool doubleTokens)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        if (doubleTokens) await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var foe = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(you, "Grand Crescendo", ZoneType.Hand);
        var entries = game.Record<CardsMovedTogetherEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(you);
        game.AddMana(you, x == 0 ? "WW" : $"{x}WW");
        game.Script(you).QueueX(x);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var citizens = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        var count = x * (doubleTokens ? 2 : 1);
        citizens.Should().HaveCount(count);
        moves.Count(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
            .Should().Be(count);
        entries.Select(entry => entry.Moves.Moves.Count(move => move.ArrivedCard is Permanent { IsToken: true }))
            .Where(entered => entered > 0).Should().Equal(count < 2 ? [] : [count]);
        foreach (var citizen in citizens)
        {
            CombatAbilities.HasIndestructible(citizen).Should().BeTrue();
            citizen.GetEffectiveSubtypes().Should().Equal(CardSubtype.Citizen);
            citizen.GetEffectiveColors().Should().BeEquivalentTo(new[] { ManaColor.White, ManaColor.Green });
            (citizen.GetEffectivePower(), citizen.GetEffectiveToughness()).Should().Be((1, 1));
        }
        CombatAbilities.HasIndestructible(ally).Should().BeTrue();
        CombatAbilities.HasIndestructible(foe).Should().BeFalse();
        CombatAbilities.HasIndestructible((Permanent)game.Place(you, "Grizzly Bears")).Should().BeFalse();
    }

    internal static bool PlaysJoined(string name) =>
        name is "Grand Crescendo" or "Release the Gremlins" or "United Front";

    [Theory]
    [InlineData("Release the Gremlins", 2)]
    [InlineData("Release the Gremlins", 4)]
    [InlineData("United Front", 2)]
    [InlineData("United Front", 4)]
    public Task TheSameXAppliesToTheWholeParagraph(string name, int seats) => PlayJoined(name, seats);

    internal static async Task PlayJoined(string name, int seats)
    {
        if (name == "Grand Crescendo")
        {
            await Crescendo(2, seats, doubleTokens: false);
            return;
        }
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var foe = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var destroys = name == "Release the Gremlins";
        ICard[] targets = destroys ? [game.Place(game.Bob, "Mind Stone"), game.Place(game.Bob, "Sol Ring")] : [];
        game.SetTurn(you);
        if (destroys) game.Script(you).QueueTargets(targets);
        await ScenarioKit.CastForX(game, you, game.Place(you, name, ZoneType.Hand), 2, destroys ? "4R" : "2WW");
        await game.ResolveAsync();
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(2);
        tokens.Should().OnlyContain(token => token.HasSubtype(destroys ? CardSubtype.Gremlin : CardSubtype.Ally)
            && token.GetEffectivePower() == 2 && token.GetEffectiveToughness() == 2);
        if (destroys) targets.Should().OnlyContain(target => target.Zone == ZoneType.Graveyard);
        else
        {
            ally.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
            foe.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        }
    }

    [Theory]
    [InlineData("2/2 white Astartes Warrior creature tokens with vigilance", "Astartes Warrior Token", true)]
    [InlineData("1/1 colorless Hero creature tokens", "Hero Token", false)]
    [InlineData("Shard tokens", "Shard Token", false)]
    public async Task OnlyTheCastEntrySuppliesX(string description, string tokenName, bool vigilance)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        const string name = "Entry fixture";
        var row = new CardEntity { Name = name, TypeLine = "Enchantment", ManaCost = "{X}{W}" };
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            $"When this enchantment enters, create X {description}.", row, out _);
        Assert.NotNull(frame);
        var definition = CardDefinition.Enchantment(name, "{X}{W}").WithAbility(frame).Build();
        var uncast = Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(definition, you));
        await game.EnterAsync(you, uncast);
        await game.ResolveAsync();
        you.Zones.Battlefield.CardsView.OfType<Permanent>().Should().NotContain(card => card.IsToken);

        var cast = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "3W");
        game.Script(you).QueueX(3);
        (await game.CastAsync(you, cast)).Should().BeTrue();
        await game.ResolveAsync();
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(3);
        tokens.Should().OnlyContain(token => token.Name == tokenName && token.HasEffectiveKeyword("Vigilance") == vigilance);
    }

    [Fact]
    public async Task CopyKeepsXAndProtectsTheCopiersTeam()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var copier = game.Players[^1];
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var otherAlly = (Permanent)game.Place(copier, "Grizzly Bears");
        game.Script(you).QueueX(2);
        await ScenarioKit.CastAndCopy(game, you, copier, "Grand Crescendo", "2WW");
        foreach (var seat in new[] { you, copier })
        {
            var tokens = seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
            tokens.Should().HaveCount(2);
            tokens.Should().OnlyContain(card => card.Owner == seat && CombatAbilities.HasIndestructible(card));
        }
        CombatAbilities.HasIndestructible(ally).Should().BeTrue();
        CombatAbilities.HasIndestructible(otherAlly).Should().BeTrue();
    }

    [Fact]
    public async Task ADepartingCasterLeavesNeitherTokensNorProtection()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var ally = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueX(2);
        await ScenarioKit.Cast(game, game.Alice, "Grand Crescendo", "2WW");
        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Should().NotContain(permanent => permanent.IsToken);
        CombatAbilities.HasIndestructible(ally).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Excalbian Gamemaster", 1)]
    [Validates("Excalbian Gamemaster", 2)]
    public async Task CountsDistinctLandNamesAndCountersOnEitherCreatureDeath(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        game.Place(you, "Plains");
        game.Place(game.Bob, "Island");
        var watcher = await ScenarioKit.Cast(game, you, "Excalbian Gamemaster", "5W");
        await game.ResolveAsync();
        var officers = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        officers.Should().HaveCount(2);
        officers.Should().OnlyContain(card => card.HasSubtype(CardSubtype.Officer)
            && card.GetEffectivePower() == 1 && card.GetEffectiveToughness() == 1);
        var ally = game.Place(you, "Grizzly Bears");
        foreach (var dying in new[] { ally, watcher })
        {
            game.Script(you).QueueTargets([officers[0]]);
            await ScenarioKit.Cast(game, game.Bob, "Doom Blade", "1B", dying);
            await game.ResolveAsync();
        }
        officers[0].Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        officers[1].Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }
}
