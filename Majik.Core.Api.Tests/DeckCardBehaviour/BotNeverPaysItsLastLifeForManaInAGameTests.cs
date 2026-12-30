using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using System.Reflection;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Players.Agents;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4115 / #4075 — the built-in bot plays Alice's seat in a real game. It
/// prefers free mana sources (the auto-pay ordering), and it never pays its
/// last life, or takes lethal damage, from a mana source to cast a spell. In a
/// gate audit, Prowess paid its last life to Fiery Islet for a spell and lost.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("what the built-in bot chooses to pay with: it never gives its last life for mana")]
public sealed class BotNeverPaysItsLastLifeForManaInAGameTests
{
    private static Task<(LiveTable T, ICard Bolt)> BotTurn(int life, params string[] lands) => BotTurn(life, "Lightning Bolt", lands);

    private static Task<(LiveTable T, ICard Bolt)> BotTurn(int life, string spell, string[] lands,
        Action<Majik.Core.Game.GameContext>? atPriority = null) =>
        BotTurn(life, spell, LiveTable.Create(new Seat(Hand: [spell], Battlefield: lands), new Seat()), atPriority);

    private static async Task<(LiveTable T, ICard Bolt)> BotTurn(int life, string spell, LiveTable t,
        Action<Majik.Core.Game.GameContext>? atPriority = null)
    {
        if (life < t.Alice.LifeTotal) t.Alice.LoseLife(t.Alice.LifeTotal - life);
        var bot = new BotPlayerAgent(t.Alice, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 1));
        var keeper = SeatProxies.Over<KeepsItsHand>(bot);
        ((KeepsItsHand)(object)keeper).AtPriority = atPriority;
        ((KeepsItsHand)(object)keeper).Inner = bot;
        t.Facade.ReplaceAliceAgent(keeper);
        var bolt = t.In(t.Alice, ZoneType.Hand, spell);
        await t.RunAsync(_ => null);
        t.Problems.Should().BeEmpty();
        return (t, bolt);
    }

    /// <summary>The bot, keeping the position's one-card hand (it would
    /// mulligan it); every other decision is the bot's.</summary>
    public class KeepsItsHand : DispatchProxy
    {
        public IPlayerAgent Inner = null!;
        public Action<Majik.Core.Game.GameContext>? AtPriority;
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m!.Name == nameof(IPlayerAgent.ChoosePriorityActionAsync) && args?.FirstOrDefault(a => a is Majik.Core.Game.GameContext) is Majik.Core.Game.GameContext ctx)
                AtPriority?.Invoke(ctx);
            if (m!.Name == nameof(IPlayerAgent.ChooseMulliganAsync)) return Task.FromResult(MulliganDecision.Keep);
            try { return m.Invoke(Inner, args); }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }

    private static Permanent On(LiveTable t, string name) =>
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.Name == name);

    [Theory]
    [InlineData("Sunbaked Canyon", "Plains")] // Burn's land: {T}, pay 1 life: add {R} or {W}
    [InlineData("Fiery Islet", "Island")]     // Prowess's land (the audit's games)
    public async Task AtOneLife_TheBotDoesNotPayItsLastLife_ToCastBolt(string costly, string other)
    {
        var (t, bolt) = await BotTurn(1, costly, other);

        t.Alice.LifeTotal.Should().Be(1, $"paying 1 life for {costly} at 1 life loses the game");
        t.Alice.HasLost.Should().BeFalse();
        bolt.Zone.Should().Be(ZoneType.Hand, $"only {costly} makes {{R}}");
        On(t, costly).IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task TwoIsletsCountTheirCombinedLifeCost(int life, bool casts)
    {
        var (t, zealot) = await BotTurn(life, "Ash Zealot", ["Fiery Islet", "Fiery Islet"]);

        zealot.Zone.Should().Be(casts ? ZoneType.Battlefield : ZoneType.Hand);
        t.Alice.LifeTotal.Should().Be(casts ? life - 2 : life);
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.Name == "Fiery Islet")
            .Should().HaveCount(2).And.OnlyContain(p => p.IsTapped == casts);
    }

    /// <summary>#4075 review D1, the bot path: the bot's auto-pay uses the
    /// fewest, cheapest sources with a cost.</summary>
    [Fact]
    public async Task TheBotCastsAshZealot_WithTheMountainAndOneCostlySource_PayingOneLife()
    {
        var (t, zealot) = await BotTurn(20, "Ash Zealot", ["Sunbaked Canyon", "Mana Confluence", "Mountain"]);

        zealot.Zone.Should().Be(ZoneType.Battlefield);
        t.Alice.LifeTotal.Should().Be(19);
        On(t, "Mountain").IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Sunbaked Canyon")]
    [InlineData("Fiery Islet")]
    public async Task AtOneLife_WithOnlyTheSourceThatCostsLife_TheBotDoesNotCast(string costly)
    {
        var (t, bolt) = await BotTurn(1, costly);

        bolt.Zone.Should().Be(ZoneType.Hand);
        t.Alice.LifeTotal.Should().Be(1);
        On(t, costly).IsTapped.Should().BeFalse();
    }

    /// <summary>#4105 review (mutations M5–M7: the bot's two flags covered for
    /// each other) — the castable list itself: at 1 life with only Sunbaked
    /// Canyon, Bolt is not castable for the bot, and it is for a person, who
    /// may choose to pay their last life.</summary>
    [Fact]
    public async Task AtOneLife_OnlyCanyon_BoltIsNotCastableForTheBot_ButIsForAPerson()
    {
        var botOffers = new List<bool>();
        var (_, bolt) = await BotTurn(1, "Lightning Bolt", ["Sunbaked Canyon"], ctx =>
        {
            var hand = ctx.Self.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Lightning Bolt");
            if (hand != null && ctx.Self.Zones.Battlefield.GetCards().Any())
                botOffers.Add(Majik.Core.Api.PriorityLegalActions.Build(ctx).CastableCardIds.Contains(hand.InstanceId));
        });
        botOffers.Should().NotBeEmpty().And.OnlyContain(offered => !offered, "the bot never pays its last life for mana");
        bolt.Zone.Should().Be(ZoneType.Hand);

        var t = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Sunbaked Canyon"]), new Seat());
        t.Alice.LoseLife(19);
        var personBolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var personOffers = new List<bool>();
        await t.RunAsync(p =>
        {
            if (t.AliceTurn && t.IsMain && p.LegalActions is { } legal) personOffers.Add(legal.CastableCardIds.Contains(personBolt.InstanceId));
            return null;
        });
        personOffers.Should().Contain(true, "a person may pay their last life; only the bot refuses");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public async Task Burn_TheBotCastsBolt_WithTheMountain_NotSunbakedCanyon(int life)
    {
        var (t, bolt) = await BotTurn(life, "Sunbaked Canyon", "Mountain");

        bolt.Zone.Should().Be(ZoneType.Graveyard, "the Mountain pays {R}");
        t.Bob.LifeTotal.Should().Be(17);
        t.Alice.LifeTotal.Should().Be(life, "Sunbaked Canyon is not used when the Mountain pays");
        On(t, "Sunbaked Canyon").IsTapped.Should().BeFalse();
        On(t, "Mountain").IsTapped.Should().BeTrue();
    }

    /// <summary>City of Brass deals its damage with a trigger on its tap (CR 603.3b), after the spell is announced:
    /// the bot counts it as it counts a painland's.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task TheBotCountsTheDamageOfTappingCityOfBrass(int life, bool casts)
    {
        var (t, bolt) = await BotTurn(life, "City of Brass");

        bolt.Zone.Should().Be(casts ? ZoneType.Graveyard : ZoneType.Hand);
        t.Alice.LifeTotal.Should().Be(casts ? life - 1 : life);
        t.Alice.HasLost.Should().BeFalse();
        On(t, "City of Brass").IsTapped.Should().Be(casts);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public async Task TheBotTapsTheMountain_BeforeCityOfBrass(int life)
    {
        var (t, bolt) = await BotTurn(life, "City of Brass", "Mountain");

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.LifeTotal.Should().Be(life);
        On(t, "City of Brass").IsTapped.Should().BeFalse();
    }

    /// <summary>The tap deals the damage, whichever ability taps the land: the {B} Urborg gives it too.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task TheBotCountsTheDamage_WhenAnotherAbilityTapsCityOfBrass(int life, bool casts)
    {
        const string Vampire = "Vampire of the Dire Moon";
        var table = LiveTable.Create(new Seat(Hand: [Vampire], Battlefield: ["City of Brass"]),
            new Seat(Battlefield: ["Urborg, Tomb of Yawgmoth"]));
        var city = On(table, "City of Brass");
        // Bob controls Urborg. Keep only City's granted mana ability and the tap trigger.
        foreach (var mana in city.Abilities.OfType<IManaAbility>().ToArray()) city.RemoveAbility(mana);
        Majik.Core.Effects.EffectiveManaAbilities.For(city, table.Facade.ContinuousEffects)
            .Should().ContainSingle().Which.ManaGenerated.Should().Be(Majik.Core.ValueObjects.ManaCost.Parse("{B}"));
        var sources = new List<object>();
        table.Facade.EventBus.Subscribe<Majik.Core.Events.ManaAbilityActivatedEvent>(e =>
        {
            if (e.Player == table.Alice) sources.Add(e.Source);
        });

        // The bot bypasses the scripted prompt that ordinarily tidies the placed hand.
        var (t, spell) = await BotTurn(life, Vampire, table, _ => table.Tidy(table.Alice));

        sources.Should().Equal(casts ? [city] : Array.Empty<object>());
        city.IsTapped.Should().Be(casts);
        t.Alice.LifeTotal.Should().Be(casts ? life - 1 : life);
        spell.Zone.Should().Be(casts ? ZoneType.Battlefield : ZoneType.Hand);
        t.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("City of Brass", 2, false)]
    [InlineData("City of Brass", 3, true)]
    [InlineData("Mana Confluence", 2, false)]
    [InlineData("Mana Confluence", 3, true)]
    [InlineData("Battlefield Forge", 2, false)]
    [InlineData("Battlefield Forge", 3, true)]
    public async Task CityOfBrassAndAnotherCostlySourceCountTheirCombinedLoss(string other, int life, bool casts)
    {
        var (t, zealot) = await BotTurn(life, "Ash Zealot", ["City of Brass", other]);

        zealot.Zone.Should().Be(casts ? ZoneType.Battlefield : ZoneType.Hand);
        t.Alice.LifeTotal.Should().Be(casts ? life - 2 : life);
        t.Alice.HasLost.Should().BeFalse();
    }

    /// <summary>Blood Moon takes the trigger with the land's other abilities (CR 305.7), so the tap is free.</summary>
    [Fact]
    public async Task UnderBloodMoon_TheBotTapsCityOfBrassAtOneLife()
    {
        var (t, bolt) = await BotTurn(1, "City of Brass", "Blood Moon");

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.LifeTotal.Should().Be(1);
    }

    /// <summary>A person's auto-pay prefers the Mountain and keeps the last life; the person may still name the
    /// land, since the damage is no part of the cost (CR 118.3, 603.3b).</summary>
    [Fact]
    public void APersonsAutoPayAvoidsCityOfBrass_ButThePersonMayNameIt()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["City of Brass", "Mountain"]), new Seat());
        var resolver = new Majik.Core.Costs.ManaPaymentResolver(t.Facade.ContinuousEffects);
        var red = Majik.Core.ValueObjects.ManaCost.Parse("{R}");
        var (city, mountain) = (On(t, "City of Brass"), On(t, "Mountain"));
        t.Alice.AutoPayKeepsLastLife = true;

        resolver.TryAutoSelectSources(t.Alice, red, out var auto).Should().BeTrue();
        auto.Sources.Should().Equal(mountain);

        mountain.Tap();
        resolver.TryAutoSelectSources(t.Alice, red, out auto).Should().BeTrue();
        auto.Sources.Should().Equal(city);
        resolver.AutoPayCosts(t.Alice, red, null, null).Should().ContainSingle().Which.Should().Contain("1 damage");

        t.Alice.LoseLife(t.Alice.LifeTotal - 1);
        resolver.TryAutoSelectSources(t.Alice, red, out _).Should().BeFalse();
        resolver.AutoPayDeclinesOnlyForLastLife(t.Alice, red).Should().BeTrue();
        resolver.CanProduceFor(t.Alice, red, new Majik.Core.Costs.SourceChoice([city])).Should().BeTrue();
    }
}
