using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class AdaptiveOmnitoolInAGameTests
{
    private const string Name = "Adaptive Omnitool";

    // CR 301.5b, 508.3a, 613.4c, 701.20a, 702.6a: cast, equip, then lose an artifact
    // between the declaration and combat damage. Both stats follow the count, and only the card taken is public.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task CastEquipAndAttackWithALiveBonusAndAPrivateChoice(int seats, bool take)
    {
        using var game = Table(seats);
        using var faults = EngineDiagnostics.Collect();
        var owner = game.Alice;
        var host = Ready(game);
        var artifact = game.Place(owner, "Ornithopter");
        game.Place(game.Bob, "Sol Ring");
        var source = await CastAndEquip(game, host, checkTiming: true);
        var draw = game.Place(owner, "Wastes", ZoneType.Library);
        var library = Stock(game, owner, "Forest", "Memnite", "Wastes", "Island", "Sol Ring", "Mountain",
            "Plains", "Ornithopter");
        var chosen = take ? library[1] : null;
        ExpectLook(game, owner, library, chosen);
        var reveals = game.Record<CardRevealedEvent>();

        Assert.Equal((4, 4), Size(host));
        Declare(game, owner, host, game.Bob);
        game.Script(owner).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Same(source, Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>()).Source);
            game.Leave(artifact, ZoneType.Graveyard);
            Assert.Equal((3, 3), Size(host));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(owner);

        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Single(game.Script(owner).LibraryPicksSeen);
        Assert.Equal(chosen is null ? [draw] : [draw, chosen], owner.Zones.Hand.GetCards());
        CheckReveals(reveals, chosen);
        var after = owner.Zones.Library.CardsView;
        var untouched = library.Skip(6).ToArray();
        var bottom = library.Take(6).Where(card => card != chosen).ToArray();
        Assert.Equal(untouched, after.Take(untouched.Length));
        Assert.Equal(bottom.Select(card => card.InstanceId).Order(),
            after.Skip(untouched.Length).Select(card => card.InstanceId).Order());
        Assert.False(bottom.SequenceEqual(after.Skip(untouched.Length)));
        Assert.Empty(faults.Faults);
    }

    // CR 109.5, 113.7a, 301.5d, 603.3a, 609.3: the Equipment's controller
    // looks at the available cards, even after the source leaves the battlefield.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnotherPlayersAttackerTriggersTheEquipmentWithAShortLibrary(int seats, bool remove)
    {
        using var game = Table(seats);
        using var faults = EngineDiagnostics.Collect();
        var owner = game.Alice;
        var attacker = game.Bob;
        var host = Ready(game);
        var source = await CastAndEquip(game, host);
        game.Place(owner, "Ornithopter");
        game.Place(attacker, "Sol Ring");
        game.Place(attacker, "Bonesplitter");
        host.ChangeController(attacker);
        host.ClearSummoningSickness();
        Assert.Same(host, source.AttachedTo);
        Assert.Equal((4, 4), Size(host));

        var library = Stock(game, owner, "Forest", "Memnite", "Island");
        var draw = game.Place(attacker, "Wastes", ZoneType.Library);
        var untouched = game.Place(attacker, "Memnite", ZoneType.Library);
        ExpectLook(game, owner, library, library[1]);
        var reveals = game.Record<CardRevealedEvent>();
        Declare(game, attacker, host, owner);
        game.Script(attacker).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var trigger = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            Assert.Same(source, trigger.Source);
            Assert.Same(owner, trigger.Controller);
            if (remove)
            {
                game.Leave(source, ZoneType.Graveyard);
                Assert.Equal((2, 2), Size(host));
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(attacker);

        Assert.Single(game.Script(owner).LibraryPicksSeen);
        Assert.Empty(game.Script(attacker).LibraryPicksSeen);
        Assert.Equal([library[1]], owner.Zones.Hand.GetCards());
        Assert.Equal([draw], attacker.Zones.Hand.GetCards());
        Assert.Equal([untouched], attacker.Zones.Library.CardsView);
        Assert.Equal(library.Where(card => card != library[1]).Select(card => card.InstanceId).Order(),
            owner.Zones.Library.CardsView.Select(card => card.InstanceId).Order());
        CheckReveals(reveals, library[1]);
        Assert.Empty(faults.Faults);
    }

    [Fact] // CR 508.3a, 603.2: two attachments trigger separately and apply separately.
    public async Task TwoToolsEachCountBothArtifactsAndResolveTheirOwnLook()
    {
        using var game = Table(4);
        using var faults = EngineDiagnostics.Collect();
        var owner = game.Alice;
        var host = Ready(game);
        var first = await CastAndEquip(game, host);
        var second = await CastAndEquip(game, host);
        var draw = game.Place(owner, "Wastes", ZoneType.Library);
        var library = Stock(game, owner, "Memnite", "Forest", "Island", "Mountain", "Plains", "Swamp", "Sol Ring");
        ExpectLook(game, owner, library, library[0]);
        game.Script(owner).QueueLibraryPick(options =>
        {
            Assert.Same(library[^1], Assert.Single(options));
            return library[^1];
        });
        var resolutions = game.Record<StackObjectResolvedEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        Assert.Equal((6, 6), Size(host));
        Declare(game, owner, host, game.Bob);
        await game.RunTurnAsync(owner);

        var sources = resolutions.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(a => a.Source).ToArray();
        Assert.Equal(2, sources.Length);
        Assert.Contains(first, sources);
        Assert.Contains(second, sources);
        Assert.Equal([draw, library[0], library[^1]], owner.Zones.Hand.GetCards());
        CheckReveals(reveals, library[0], library[^1]);
        Assert.Empty(faults.Faults);
    }

    [Fact]
    public async Task ARealBotEquipsAttacksAndTakesAnArtifact()
    {
        using var game = new TestGame(bob: new(Life: 3), seed: 342, playersGame: true);
        using var faults = EngineDiagnostics.Collect();
        var bot = game.Alice;
        var host = Ready(game);
        var source = (Permanent)game.Place(bot, Name);
        Assert.True(CardImplementation.IsPlayable(source, out var refusal), refusal);
        for (var land = 0; land < 3; land++) game.Place(bot, "Mountain");
        var library = Stock(game, bot, "Wastes", "Sol Ring", "Island", "Mountain", "Plains", "Forest");
        var activations = game.Record<AbilityActivatedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.SetAgent(bot, BotSeat.Create(bot, "Equipment fixture", seed: 62));

        var result = await game.PlayOnAsync(bot, turn: 2, lastTurn: 2);

        Assert.Single(activations, e => ReferenceEquals(e.Ability.Source, source));
        Assert.Same(host, source.AttachedTo);
        Assert.Same(host, Assert.Single(attacks).Attacker);
        CheckReveals(reveals, library[1]);
        Assert.Same(bot, result.Winner);
        Assert.Empty(faults.Faults);
    }

    private static TestGame Table(int seats) =>
        new(seed: 342, carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);

    private static Permanent Ready(TestGame game)
    {
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        host.ClearSummoningSickness();
        return host;
    }

    private static async Task<Permanent> CastAndEquip(TestGame game, Permanent host, bool checkTiming = false)
    {
        var owner = game.Alice;
        var source = (Permanent)game.Place(owner, Name, ZoneType.Hand);
        Assert.True(CardImplementation.IsPlayable(source, out var refusal), refusal);
        game.SetTurn(owner);
        game.AddMana(owner, "2");
        Assert.True(await game.CastAsync(owner, source));
        Assert.True(owner.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Null(source.AttachedTo);

        var equip = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        if (checkTiming)
        {
            game.AddMana(owner, "2");
            Assert.False(OffersEquip(game, source, equip));
            game.SetTurn(owner, StepStateType.DeclareAttackers);
            game.AddMana(owner, "3");
            Assert.False(OffersEquip(game, source, equip));
            game.SetTurn(owner);
            owner.EmptyManaPool();
        }
        game.AddMana(owner, "3");
        Assert.True(OffersEquip(game, source, equip));
        Assert.True(await game.ActivateAsync(owner, equip, host));
        Assert.True(owner.ManaPool.IsEmpty);
        Assert.Null(source.AttachedTo);
        await game.ResolveAsync();
        Assert.Same(host, source.AttachedTo);
        return source;
    }

    private static bool OffersEquip(TestGame game, Permanent source, IActivatedAbility equip) =>
        KeywordLines.Offer(game, game.Alice).ActivatableAbilities.Any(
            a => a.PermanentInstanceId == source.InstanceId && a.AbilityId == equip.Id);

    private static (int Power, int Toughness) Size(Permanent host) =>
        (host.GetEffectivePower(), host.GetEffectiveToughness());

    private static void Declare(TestGame game, Player attacker, Permanent host, Player defender) =>
        game.Script(attacker).QueueAttackers(new CombatPlan([new(host, defender)]));

    private static ICard[] Stock(TestGame game, Player owner, params string[] names) =>
        [.. names.Select(name => game.Place(owner, name, ZoneType.Library))];

    private static void ExpectLook(TestGame game, Player owner, ICard[] library, ICard? chosen) =>
        game.Script(owner).QueueLibraryPick(options =>
        {
            var looked = library.Take(6).ToArray();
            Assert.Equal(looked.Where(card => card.Name is "Memnite" or "Sol Ring" or "Ornithopter"), options);
            Assert.All(looked, card => Assert.True(HiddenZoneReveals.GrantsSight(card, owner)));
            Assert.All(library.Skip(6), card => Assert.False(HiddenZoneReveals.GrantsSight(card, owner)));
            foreach (var other in game.Players.Where(seat => seat != owner))
                Assert.All(library, card => Assert.False(HiddenZoneReveals.GrantsSight(card, other)));
            return chosen;
        });

    private static void CheckReveals(IEnumerable<CardRevealedEvent> reveals, params ICard?[] chosen)
    {
        var events = reveals.ToArray();
        Assert.Equal(chosen.OfType<ICard>(), events.Select(e => e.Card));
        Assert.All(events, e => Assert.Null(e.Viewers));
    }
}
