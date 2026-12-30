using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(PayAndTapTargetFamily), "family:pay-and-tap-target", "row:4a014063ab17")]
[PlaysFamily(FamilyName)]
public sealed partial class PayAndTapTargetProofTests(ITestOutputHelper output)
{
    internal const string FamilyName = "pay-and-tap-target";
    internal const string FamilyId = "line." + FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static readonly string[] Playable =
    [
        "Akroan Jailer", "Akroan Mastiff", "Benalish Trapper", "Blinding Drone", "Blinding Mage", "Blinding Souleater",
        "Checkpoint Officer", "Clockwork Drawbridge",
        "Collector's Case",
        "Dazzling Ramparts", "Elite Arrester", "Fan Bearer",
        "Frostbridge Guard", "Gavony Trapper", "Gideon's Lawkeeper", "Goldmeadow Harrier", "Loxodon Mystic",
        "Innocence Kami", "Master Decoy", "Mothrider Patrol", "Naya Battlemage", "Nebelgast Beguiler", "Nomad Decoy", "Ostiary Thrull", "Rathi Trapper",
        "Spinning Wheel", "Squall Drifter", "Staff of Domination", "Stalking Assassin", "Stormscape Apprentice", "Thornscape Apprentice", "Trip Noose", "Tyrant's Machine",
    ];

    private static readonly string[] Refused =
    [
        "Arashin Sunshield", "Giant Killer // Chop Down",
        "Proud Mentor", "Sinew Dancer", "Whipcorder",
    ];

    private static WholeLineFamily Family => FamilyRegistry.LineFamily(FamilyName);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void ReadsExactlyTheCatalogRow_AndClaimsExactlyThePlayableCards()
    {
        if (!FamilyCards.ReleaseUses(Family)) return;
        using var allCards = CardFilter.EveryCard();
        var hits = FamilyCards.PoolLines()
            .SelectMany(pair => pair.Lines.Select(line => (pair.Card, Line: line, Reading: Family.Read(pair.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null).ToArray();
        hits.Select(hit => hit.Card.Name).Should().BeEquivalentTo(Playable.Concat(Refused));
        foreach (var (card, line, reading) in hits)
        {
            Family.TryRender(reading!).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        }

        Family.PlayedCards().Should().BeEquivalentTo(Playable);
        Family.Claims().Select(claim => claim.Item1.Card).Should().BeEquivalentTo(Playable);
        Playable.Where(card => !GeneratedCardInventory.Contains(card)).Should().BeEmpty();
        var verdicts = CardPlayability.RefusedIn(Playable.Concat(Refused), EmbeddedCardRepository.Shared);
        verdicts.Select(verdict => verdict.Name).Should().BeEquivalentTo(Refused);
        foreach (var verdict in verdicts) output.WriteLine($"{verdict.Name}: {verdict.Reason}");
    }

    [Theory]
    [InlineData("{W}, {T}: Tap target creature")]
    [InlineData("{W}, {T}: Tap target creature. Draw a card.")]
    [InlineData("{W}, {T}, Discard a card: Tap target creature.")]
    [InlineData("{X}, {T}: Tap target creature.")]
    [InlineData("{Z}, {T}: Tap target creature.")]
    [InlineData("{W}, {T}: Tap target artifact.")]
    [InlineData("{W}, {T}: Untap target creature.")]
    [InlineData("{W}, {T}: Tap target creature unless it has flying.")]
    [InlineData("Corrupted — {1}, {T}: Tap target creature.")]
    [InlineData("Stunning Strike — {W}, {T}: Tap target creature.")]
    [InlineData("Invented face: {W}, {T}: Tap target creature.")]
    [InlineData("Equipped creature has “{W}, {T}: Tap target creature.”")]
    [InlineData("Choose one — • {W}, {T}: Tap target creature.")]
    public void NeighboringLinesAreNotRead(string text) => Family.Read(null, text).Should().BeNull();

    public static TheoryData<string> Cards => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.ThreeSeats));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task NamedCard(string card) => PlayCard(card, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task EveryCardUnderAnotherControllersControl() =>
        new PayAndTapTargetProof().Sweep("", Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task EveryCardAtThreeSeats() =>
        new PayAndTapTargetProof().Sweep("", Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task EveryCardAsATokenCopy() =>
        new PayAndTapTargetProof().Sweep("", Variant.Copy, PlayCard, output);

    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(256)]
    public async Task OfferAndResolveAcrossThreeSeats(int candidates)
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = (Permanent)game.Place(game.Carol, "Trip Noose");
        var targets = Enumerable.Range(0, candidates).Select(i =>
        {
            var creature = (Permanent)game.Place(i % 2 == 0 ? game.Bob : game.Alice, "Grizzly Bears");
            if (i % 2 == 1) EffectDef.GrantKeywords.GrantTo(creature, "protection from artifacts");
            return creature;
        }).ToArray();
        game.AddMana(game.Carol, "2");
        var offer = TimeSpan.Zero;
        Benchmark.Within(TimeSpan.MaxValue, () =>
            PriorityLegalActions.Build(game.Context(game.Carol), game.Services.Effects).ActivatableAbilities
                .Should().ContainSingle(action => action.PermanentInstanceId == source.InstanceId),
            elapsed => offer = elapsed);
        var taps = game.Record<PermanentTappedEvent>();
        (await game.ActivateAsync(game.Carol, Ability(source), targets[0])).Should().BeTrue();
        game.Script(game.Carol).TargetRequestsSeen.Single().LegalCandidates.Should().HaveCount((candidates + 1) / 2);
        var resolution = TimeSpan.Zero;
        await Benchmark.OnceAsync(TimeSpan.MaxValue, game.ResolveAsync, elapsed => resolution = elapsed);
        taps.Select(tap => tap.Permanent).Should().Equal(source, targets[0]);
        output.WriteLine($"{candidates} candidates, offer {offer.TotalMilliseconds:F3} ms, resolution {resolution.TotalMilliseconds:F3} ms");
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var source = table.Put(name);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var bystander = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Plains");
        var line = Family.LinesOf(name).Single().Text;
        await Play(game, table.You, source, target, bystander, line[..line.IndexOf(',')]);
    }

    private static bool IsPump(ActivatedAbility ability) =>
        ability.Definition is ActivatedAbilityDef frame && TurnChangeRows.Of(frame.Effect) is not null;

    // Stalking Assassin also prints a targeted destroy, which is targeted-removal-activation's.
    private static bool OtherInstruction(ActivatedAbility ability) =>
        ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Destroy or EffectDef.LoseLife or EffectDef.Regenerate or EffectDef.Untap };

    internal static ActivatedAbility Ability(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Should()
            // A Battlemage also prints a targeted pump, which is pump-activation's.
            .ContainSingle(ability => ability.TargetRequests.Count == 1
                    && ability.TargetRequests[0].MaxTargets == 1
                    && !IsPump(ability) && !OtherInstruction(ability),
                "the printed line gives the source a targeted ability").Which;

    internal static async Task Play(TestGame game, Player player, Permanent source, Permanent target, Permanent bystander, string mana)
    {
        var ability = Ability(source);
        if (mana == "{W/P}") mana = "{W}";
        game.AddMana(player, mana);
        var taps = game.Record<PermanentTappedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        var before = Snapshot.Of(game);
        var script = game.Script(player);
        game.SetAgent(player, new TargetAgent(script, request =>
        {
            request.MinTargets.Should().Be(1);
            request.MaxTargets.Should().Be(1);
            request.LegalCandidates.Should().Contain(target).And.Contain(bystander).And.NotContain(item => item is Land);
            source.IsTapped.Should().BeFalse("CR 602.2b and 601.2c choose targets before costs are paid");
            player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(mana)));
            return [target];
        }));
        (await game.ActivateAsync(player, ability)).Should().BeTrue();
        game.SetAgent(player, script);
        source.IsTapped.Should().BeTrue();
        target.IsTapped.Should().BeFalse("the target untapped while players receive priority");
        game.Services.Stack.GetAll().Should().ContainSingle();
        player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("")));
        taps.Select(tap => tap.Permanent).Should().Equal(source);
        await game.ResolveAsync();
        resolved.Should().ContainSingle();
        target.IsTapped.Should().BeTrue();
        bystander.IsTapped.Should().BeFalse();
        taps.Select(tap => tap.Permanent).Should().Equal(source, target);
        taps.Last().CausedBy.Should().BeSameAs(player);
        Snapshot.Of(game).Should().BeEquivalentTo(before);
    }

    private sealed class TargetAgent(ScriptedAgent script, Func<TargetRequest, IReadOnlyList<object>> choose) : StubAgent, IPlayerAgent
    {
        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult(choose(request));

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext context, PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }

    [Theory]
    [InlineData("control")]
    [InlineData("leave")]
    [InlineData("blink")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task SourceChangesWhileTheActivationKeepsItsController(string change)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var taps = game.Record<PermanentTappedEvent>();
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        if (change == "control") game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        else if (change == "leave") game.Leave(source, ZoneType.Graveyard);
        else await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", source);
        await game.ResolveAsync();
        target.IsTapped.Should().BeTrue("CR 113.7a keeps the ability on the stack");
        taps.Last().CausedBy.Should().BeSameAs(game.Alice, "CR 113.8 keeps the activating controller");
    }
}
