using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CopiedBattlefieldAbilityVisibilityInAGameTests
{
    private const string Hoard = "Dragon's Hoard";
    private const string Dragon = "Universal Automaton";
    private const string Bears = "Grizzly Bears";
    private const string Servant = "Dragonlord's Servant";
    private const string Regent = "Thunderbreak Regent";
    private const string Traveler = "Doomed Traveler";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheShownCopyCanEarnGoldUntilTheOriginalTextReturns(bool copyHoard)
    {
        using var game = new TestGame();
        var recipient = (Permanent)game.Place(game.Alice, copyHoard ? Bears : Hoard);
        var donor = (Permanent)game.Place(game.Bob, copyHoard ? Hoard : Bears);
        var original = recipient.Ref;
        CopyEffects.RegisterCopy(game.Services.Effects, recipient, donor, expiresAtEndOfTurn: true);
        recipient.GetEffectiveName().Should().Be(copyHoard ? Hoard : Bears);

        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(copyHoard ? 1 : 0);
        await game.ResolveAsync();
        recipient.Counters.Count(CounterType.Gold).Should().Be(copyHoard ? 1 : 0);

        game.Services.Effects.ExpireEndOfTurn();
        recipient.Ref.Should().Be(original);
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(copyHoard ? 0 : 1);
        await game.ResolveAsync();
        recipient.Counters.Count(CounterType.Gold).Should().Be(1);
        donor.Counters.Count(CounterType.Gold).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheShownCopyChangesBothThePriceAndTheRealManaPayment(bool copyServant)
    {
        using var game = new TestGame();
        var recipient = (Permanent)game.Place(game.Alice, copyServant ? Bears : Servant);
        var donor = (Permanent)game.Place(game.Bob, copyServant ? Servant : Bears);
        CopyEffects.RegisterCopy(game.Services.Effects, recipient, donor, expiresAtEndOfTurn: true);
        recipient.GetEffectiveName().Should().Be(copyServant ? Servant : Bears);
        var spell = game.Place(game.Alice, Regent, ZoneType.Hand);
        game.AddMana(game.Alice, "1RR");

        Price(spell).Should().Be(copyServant ? "{1}{R}{R}" : "{2}{R}{R}");
        (await game.CastAsync(game.Alice, spell)).Should().Be(copyServant);
        spell.Zone.Should().Be(copyServant ? ZoneType.Stack : ZoneType.Hand);
        game.Alice.ManaPool.IsEmpty.Should().Be(copyServant);
        if (copyServant) await game.ResolveAsync();

        game.Services.Effects.ExpireEndOfTurn();
        var next = copyServant ? game.Place(game.Alice, Regent, ZoneType.Hand) : spell;
        Price(next).Should().Be(copyServant ? "{2}{R}{R}" : "{1}{R}{R}");
        if (copyServant) game.AddMana(game.Alice, "1RR");
        (await game.CastAsync(game.Alice, next)).Should().Be(!copyServant);
        next.Zone.Should().Be(copyServant ? ZoneType.Hand : ZoneType.Stack);
        game.Alice.ManaPool.IsEmpty.Should().Be(!copyServant);

        string Price(ICard card) => CastOptions.Candidates(game.Alice, game.Context()).Single(option =>
            ReferenceEquals(option.Card, card) && option.Kind == "Normal").ManaCost.ToBraceString();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ADepartureLooksBackAtTheAbilityOfTheShownCopy(bool copyTraveler, bool token)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(token ? game.Bob : game.Alice, copyTraveler ? Bears : Traveler);
        var recipient = token ? TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones).Single() : original;
        var donor = (Permanent)game.Place(game.Bob, copyTraveler ? Traveler : Bears);
        CopyEffects.RegisterCopy(game.Services.Effects, recipient, donor);

        game.Leave(recipient, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(copyTraveler ? 1 : 0);
        await game.ResolveAsync();

        var spirits = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(permanent =>
            permanent.IsToken && permanent.HasSubtype(CardSubtype.Spirit));
        spirits.Should().HaveCount(copyTraveler ? 1 : 0).And.OnlyContain(spirit => spirit.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreviouslyMatchedFiringSurvivesAChangeInCopiableText(bool onStack)
    {
        using var game = new TestGame();
        var recipient = (Permanent)game.Place(game.Alice, Hoard);
        var donor = (Permanent)game.Place(game.Bob, Bears);
        await game.EnterAsync(game.Alice, Dragon);
        if (onStack)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
            game.Services.Stack.GetAll().Should().ContainSingle();
        }

        CopyEffects.RegisterCopy(game.Services.Effects, recipient, donor);
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(onStack ? 0 : 1);
        await game.ResolveAsync();
        recipient.Counters.Count(CounterType.Gold).Should().Be(1);
    }

    [Fact]
    public async Task AnIndependentGrantAndAnUnattachedListenerKeepTheirExactSources()
    {
        using var game = new TestGame();
        var recipient = (Permanent)game.Place(game.Alice, Hoard);
        var donor = (Permanent)game.Place(game.Bob, Bears);
        var granted = EntryCounter(recipient, game.Alice, CounterType.Charge);
        var independentlyRegistered = EntryCounter(recipient, game.Alice, CounterType.Lore);
        var layers = game.Services.Effects;
        layers.Register(AbilityEffects.Gains(recipient, GrantedAbility.Of(granted, "entry grant"), untilEndOfTurn: false));
        game.Services.Triggers.RegisterTriggeredAbility(independentlyRegistered);
        CopyEffects.RegisterCopy(layers, recipient, donor);

        recipient.Abilities.Should().Contain(ability => ReferenceEquals(ability, granted)).And.NotContain(independentlyRegistered);
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();
        recipient.Counters.Count(CounterType.Charge).Should().Be(1);
        recipient.Counters.Count(CounterType.Lore).Should().Be(1);
        recipient.Counters.Count(CounterType.Gold).Should().Be(0);
    }

    [Fact]
    public async Task EarthbendsDelayedTriggerReturnsTheCopiedPermanentExactlyOnce()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var donor = (Permanent)game.Place(game.Bob, Bears);
        game.Script(game.Alice).QueueTargets([land]);
        await game.EnterAsync(game.Alice, "Badgermole Cub");
        await game.ResolveAsync();
        var delayed = game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
            .Should().ContainSingle().Which;
        delayed.About.Names(land).Should().BeTrue();
        var before = land.Ref;

        CopyEffects.RegisterCopy(game.Services.Effects, land, donor);
        game.Services.Triggers.WaitingOrDelayed.Should().Contain(delayed);
        land.Abilities.Should().NotContain(delayed);
        game.Leave(land, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        land.Zone.Should().Be(ZoneType.Battlefield);
        land.GetEffectiveName().Should().Be("Forest");
        land.Ref.Should().NotBe(before);
        land.IsTapped.Should().BeTrue();

        game.Leave(land, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(0);
        land.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task TheWinningCopysConditionalGrantFollowsItsConditionAndRestoresAfterAnOverlay()
    {
        using var game = new TestGame();
        var recipient = (Permanent)game.Place(game.Alice, Hoard);
        var donor = game.Place(game.Bob, new Creature("Conditional trigger witness", "{2}{G}", 2, 2));
        var blank = (Permanent)game.Place(game.Bob, Bears);
        donor.AddAbility(new ConditionalSelfGrant(EntryCounter(donor, game.Bob, CounterType.Charge),
            permanent => !permanent.IsTapped, keyword: null, text: "As long as this creature is untapped",
            grantedText: null));
        var layers = game.Services.Effects;
        CopyEffects.RegisterCopy(layers, recipient, donor);
        var grant = recipient.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Which;
        var overlay = CopyEffects.RegisterCopy(layers, recipient, blank);

        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(0);
        layers.Unregister(overlay);
        recipient.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Which.Should().BeSameAs(grant);
        await game.EnterAsync(game.Alice, Dragon);
        await game.ResolveAsync();
        recipient.Counters.Count(CounterType.Charge).Should().Be(1);

        using (game.Game.EnterScope()) recipient.Tap();
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        recipient.Counters.Count(CounterType.Charge).Should().Be(1);
        recipient.Counters.Count(CounterType.Gold).Should().Be(0);
    }

    [Theory]
    [InlineData("reduction", "{1}{R}{R}")]
    [InlineData("increase", "{4}{R}{R}")]
    [InlineData("minimum", "{3}{R}{R}")]
    public void LegacyBattlefieldModifiersReadOnlyTheWinningCopy(string kind, string modified)
    {
        using var game = new TestGame();
        var fixture = game.Place(game.Alice, new Creature("Cost modifier witness", "{2}{G}", 2, 2));
        var blank = (Permanent)game.Place(game.Alice, Bears);
        var spell = game.Place(game.Alice, Regent, ZoneType.Hand);
        fixture.AddAbility(kind switch
        {
            "reduction" => new SpellCostReductionAbility(_ => true, (_, _) => 1, "discount"),
            "increase" => new SpellCostIncreaseAbility(_ => true, (_, _) => 2, "tax"),
            "minimum" => new SpellCostMinimumAbility(_ => true, 5, "minimum"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        });

        Price().Should().Be(modified);
        var firstOverlay = CopyEffects.RegisterCopy(game.Services.Effects, fixture, blank);
        Price().Should().Be("{2}{R}{R}");

        game.Services.Effects.Unregister(firstOverlay);
        CopyEffects.RegisterCopy(game.Services.Effects, blank, fixture);
        game.Leave(fixture, ZoneType.Exile);
        Price().Should().Be(modified);

        string Price() => CastOptions.Candidates(game.Alice, game.Context()).Single(option =>
            ReferenceEquals(option.Card, spell) && option.Kind == "Normal").ManaCost.ToBraceString();
    }

    [Fact]
    public async Task AGameForkCanUncoverItsOwnPreviousCopyWhileLiveRemainsCovered()
    {
        using var game = new TestGame();
        var recipient = (Permanent)game.Place(game.Alice, Hoard);
        var lowerDonor = (Permanent)game.Place(game.Bob, Hoard);
        var upperDonor = (Permanent)game.Place(game.Bob, Bears);
        CopyEffects.RegisterCopy(game.Services.Effects, recipient, lowerDonor);
        CopyEffects.RegisterCopy(game.Services.Effects, recipient, upperDonor, expiresAtEndOfTurn: true);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkRecipient = (Permanent)fork.State.CardMap[recipient.InstanceId];
        var forkSeat = forkRecipient.Controller!;

        using (fork.Game.EnterScope())
        {
            forkRecipient.GetEffectiveName().Should().Be(Bears);
            var first = fork.Game.CreateCard(forkSeat, Dragon);
            fork.Game.Services.Zones.MoveCardTo(first, ZoneType.Battlefield, forkSeat);
            fork.Game.Services.Triggers.PendingCount.Should().Be(0);

            fork.Game.Services.Effects.ExpireEndOfTurn();
            forkRecipient.GetEffectiveName().Should().Be(Hoard);
            var second = fork.Game.CreateCard(forkSeat, Dragon);
            fork.Game.Services.Zones.MoveCardTo(second, ZoneType.Battlefield, forkSeat);
            fork.Game.Services.Triggers.PendingCount.Should().Be(1);
        }

        recipient.GetEffectiveName().Should().Be(Bears);
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    private static TriggeredAbility EntryCounter(Permanent source, Player player, CounterType counter) =>
        new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon)),
            new EffectDef.PutCounters(new Affected.ThisObject(), counter, 1)).Build(source, player);
}
