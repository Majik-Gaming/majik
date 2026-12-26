using System.Runtime.CompilerServices;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.DoneRecords.SecondEffects.EntryAbilitySecondEffects;

// Run with the existing catalog guard shard.
namespace Majik.Core.Api.Tests.DoneRecords.SecondEffects;

internal sealed class EntryAbilitySecondEffects : ISecondEffectGames
{
    internal const string Garden = "Khalni Garden";
    internal const string Oak = "Ambassador Oak";
    internal const string Puzzleknot = "Cogworker's Puzzleknot";
    internal const string Festival = "Clachan Festival";
    internal const string Ghoul = "Diregraf Ghoul";
    internal const string Diamond = "Charcoal Diamond";
    internal const string Bridge = "Mistvault Bridge";
    internal const string Fortress = "Glacial Fortress";
    internal const string Town = "Port Town";
    internal const string Island = "Island";
    internal const string Harbinger = "Harbinger of the Seas";
    internal const string Tribulation = "Temporal Tribulation";
    internal const string Clone = "Clone";
    internal const string Steel = "Sculpting Steel";
    internal const string EnchantmentCopy = "Copy Enchantment";
    internal const string LandCopy = "Copy Land";
    internal const string Vesuva = "Vesuva";
    internal const string Rite = "Rite of Replication";
    internal const string Shift = "Reality Shift";
    internal const string Bear = "Grizzly Bears";
    internal const string Seas = "Spreading Seas";
    internal const string Mountain = "Mountain";
    internal const string Citadel = "Darksteel Citadel";

    private const string Triggered = "triggered";
    private const string Tapped = "enters-tapped";
    private const string Unless = "enters-tapped-unless-you-control";
    private const string Entry = "source/entry";
    private const string Replacement = "source/entry replacement";
    private const string Trigger = ".When";
    private const string TapCitation = "family:enters-tapped(this)";
    private const string TokenCitation = "family:triggered(self-trigger-creature-token;When ~ enters^ create ";
    private const string GardenCitation = TokenCitation + "a 0/1 green Plant creature token.)";
    private const string OakCitation = TokenCitation + "a 1/1 green Elf Warrior creature token.)";
    private const string PuzzleknotCitation = TokenCitation + "a 1/1 colorless Servo artifact creature token.)";
    private const string FestivalCitation = TokenCitation + "two 1/1 green and white Kithkin creature tokens.)";
    private const string Copy = "copy";
    private const string TokenCopy = "token copy";
    private const string FaceDown = "face down";
    private const string Simultaneous = "simultaneous entry";
    private const string Abilities = "Abilities";

    public IEnumerable<SecondEffectGame> Games =>
    [
        TriggerGame(Entry, Abilities, Garden, GardenCitation, "this land", nameof(EntryAbilityGames.AnIslandLosesItsEntryAbilities), Harbinger),
        TapGame(Replacement, Abilities, Garden, nameof(EntryAbilityGames.AnIslandLosesItsEntryAbilities), Harbinger),
        TriggerGame(Entry + "/land", Simultaneous, Garden, GardenCitation, "this land",
            nameof(EntryAbilityGames.AnArrivingLandSeesItsPeerWhenTriggersAreChecked), Harbinger, Tribulation),
        TapGame(Replacement + "/land", Simultaneous, Garden,
            nameof(EntryAbilityGames.AnArrivingLandDoesNotSeeItsPeerWhenReplacementsAreChecked), Harbinger, Tribulation),
        TapGame(Replacement + "/artifact land", Simultaneous, Bridge,
            nameof(EntryAbilityGames.AnArrivingArtifactLandDoesNotSeeItsPeerWhenReplacementsAreChecked), Harbinger, Tribulation),
        TriggerGame(Entry + "/land", Copy, Garden, GardenCitation, "this land",
            nameof(EntryAbilityGames.VesuvaGetsTheCopiedLandsTrigger), Vesuva),
        TriggerGame(Entry + "/creature", Copy, Oak, OakCitation, "this creature",
            nameof(EntryAbilityGames.ACreatureCopyGetsTheCopiedTrigger), Clone),
        TriggerGame(Entry + "/creature", TokenCopy, Oak, OakCitation, "this creature",
            nameof(EntryAbilityGames.ACreatureTokenGetsTheCopiedTrigger), Rite),
        TriggerGame(Entry + "/creature", FaceDown, Oak, OakCitation, "this creature",
            nameof(EntryAbilityGames.AFaceDownCreatureHasNoPrintedTrigger), Shift, Bear),
        TriggerGame(Entry + "/artifact", Copy, Puzzleknot, PuzzleknotCitation, "this artifact",
            nameof(EntryAbilityGames.AnArtifactCopyGetsTheCopiedTrigger), Steel),
        TriggerGame(Entry + "/enchantment", Copy, Festival, FestivalCitation, "this enchantment",
            nameof(EntryAbilityGames.AnEnchantmentCopyGetsTheCopiedTrigger), EnchantmentCopy),
        TapGame(Replacement + "/creature", Copy, Ghoul, nameof(EntryAbilityGames.ACreatureCopyGetsTheCopiedReplacement), Clone),
        TapGame(Replacement + "/creature", TokenCopy, Ghoul, nameof(EntryAbilityGames.ACreatureTokenGetsTheCopiedReplacement), Rite),
        TapGame(Replacement + "/creature", FaceDown, Ghoul, nameof(EntryAbilityGames.AFaceDownCreatureHasNoPrintedReplacement), Shift, Bear),
        TapGame(Replacement + "/artifact", Copy, Diamond, nameof(EntryAbilityGames.AnArtifactCopyGetsTheCopiedReplacement), Steel),
        TapGame(Replacement + "/land", Copy, Garden, nameof(EntryAbilityGames.ALandCopyGetsTheCopiedReplacement), LandCopy),
        TapGame(Replacement + "/artifact land", Copy, Bridge, nameof(EntryAbilityGames.AnArtifactLandCopyGetsTheCopiedReplacement), Steel),
        TapGame(Replacement + "/artifact land", Abilities, Bridge, nameof(EntryAbilityGames.ABridgeLosesItsAbilitiesAndKeepsItsArtifactType), Harbinger),
        new(new(Unless, "operand/entry condition", "Subtypes", ReadTime.Event), Fortress,
            "family:enters-tapped-unless-you-control(Plains or Island)", "ability[0]",
            EntersTappedUnlessYouControlFamily.Ability(CardSubtype.Plains, CardSubtype.Island), typeof(EntryAbilityGames),
            nameof(EntryAbilityGames.ACheckLandUsesTheOtherLandsCurrentType), [2], [Seas, Mountain, Citadel]),
        new(new("reveal-or-enters-tapped", Replacement, Abilities, ReadTime.Event), Town,
            "family:reveal-or-enters-tapped(Plains or Island)", "ability[0]",
            new RevealOrEntersTappedDef(Seq.Of(CardSubtype.Plains, CardSubtype.Island)), typeof(EntryAbilityGames),
            nameof(EntryAbilityGames.AnIslandLosesItsRevealChoice), [2], [Harbinger, Island]),
    ];

    private static SecondEffectGame TriggerGame(string role, string property, string card, string citation, string reference,
        string method, params string[] helpers) =>
        new(new(Triggered, role, property, ReadTime.Event), card, citation, "ability[0]" + Trigger,
            new TriggerDef.EntersSelf(reference), typeof(EntryAbilityGames), method, [2], helpers);

    private static SecondEffectGame TapGame(string role, string property, string card, string method, params string[] helpers) =>
        new(new(Tapped, role, property, ReadTime.Event), card, TapCitation, "ability[0]",
            new EntersTappedDef(), typeof(EntryAbilityGames), method, [2], helpers);

    // Refine the existing catalog slots from the cited node and its own face. A token or a copy is
    // a way this operation can enter a game (CR 111.3, 707.2), so its witness is indexed by the model's face.
    internal static IEnumerable<ReadSlot> Refine(ReadSlot slot, PrintedFace face)
    {
        var role = slot.Key.Role + "/" + (face.Types.Contains(CardType.Land)
            ? face.Types.Contains(CardType.Artifact) ? "artifact land" : "land"
            : face.Types.Contains(CardType.Creature) ? "creature"
            : face.Types.Contains(CardType.Artifact) ? "artifact"
            : face.Types.Contains(CardType.Enchantment) ? "enchantment" : "other permanent");

        yield return WithKey(slot, role, Copy);
        if (face.Types.Contains(CardType.Creature))
        {
            yield return WithKey(slot, role, Abilities);
            yield return WithKey(slot, role, TokenCopy);
            yield return WithKey(slot, role, FaceDown);
        }
        if (face.Types.Contains(CardType.Land))
        {
            if (face.Types.Contains(CardType.Artifact)) yield return WithKey(slot, role, Abilities);
            yield return WithKey(slot, role, Simultaneous);
        }
    }

    private static ReadSlot WithKey(ReadSlot slot, string role, string property) =>
        slot with { Key = slot.Key with { Role = role, Property = property, Time = ReadTime.Event } };
}

[Trait("Category", "Guard")]
public sealed class EntryAbilityGames
{
    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnIslandLosesItsEntryAbilities(int seats)
    {
        using var game = Table(seats);
        await Cast(game, game.Alice, Harbinger, "1UU");

        var land = await PlayLand(game, Garden);

        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.Island));
        Assert.False(land.IsTapped); // CR 305.7, 614.12
        Assert.Empty(Tokens(game.Alice)); // CR 305.7, 603.6a

        using var control = Table(seats);
        var plain = await PlayLand(control, Garden);
        Assert.True(plain.IsTapped);
        Assert.Equal("Plant Token", Assert.Single(Tokens(control.Alice)).Name);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnArrivingLandSeesItsPeerWhenTriggersAreChecked(int seats)
    {
        using var game = Table(seats);
        var land = await ReturnWithHarbinger(game, Garden);

        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.Island));
        Assert.Empty(Tokens(game.Alice)); // CR 603.6a: Harbinger is already present in the event's board.
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnArrivingLandDoesNotSeeItsPeerWhenReplacementsAreChecked(int seats)
    {
        using var game = Table(seats);
        var land = await ReturnWithHarbinger(game, Garden);

        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.Island));
        Assert.True(land.IsTapped); // CR 614.12: Harbinger was absent when the tap replacement was checked.
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnArrivingArtifactLandDoesNotSeeItsPeerWhenReplacementsAreChecked(int seats)
    {
        using var game = Table(seats);
        var bridge = await ReturnWithHarbinger(game, Bridge);

        Assert.True(CurrentCharacteristics.HasSubtype(bridge, CardSubtype.Island));
        Assert.True(CurrentCharacteristics.HasType(bridge, CardType.Artifact));
        Assert.True(bridge.IsTapped); // CR 614.12: Harbinger was absent when the tap replacement was checked.
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task VesuvaGetsTheCopiedLandsTrigger(int seats)
    {
        using var game = Table(seats);
        var donor = Put(game, game.Players.Last(), Garden);
        game.Script(game.Alice).QueueFromPile(donor);
        var land = await PlayLand(game, Vesuva);

        AssertCopy(game, land, donor);
        Assert.Equal("Plant Token", Assert.Single(Tokens(game.Alice)).Name); // CR 603.6a, 707.2
        Assert.Empty(Tokens(game.Players.Last()));
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ACreatureCopyGetsTheCopiedTrigger(int seats)
    {
        using var game = Table(seats);
        await CopyPermanent(game, Oak, Clone, "3U");

        Assert.Equal("Elf Warrior Token", Assert.Single(Tokens(game.Alice)).Name);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ACreatureTokenGetsTheCopiedTrigger(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyToken(game, Oak);

        Assert.Equal("Elf Warrior Token", Assert.Single(Tokens(game.Alice), token => token != copy).Name);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AFaceDownCreatureHasNoPrintedTrigger(int seats)
    {
        using var game = Table(seats, top: Oak);
        var hidden = await Manifest(game, Oak);

        Assert.Empty(Tokens(game.Alice)); // CR 603.6a, 708.2
        Assert.True(hidden.IsFaceDown);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnArtifactCopyGetsTheCopiedTrigger(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyPermanent(game, Puzzleknot, Steel, "3");

        Assert.True(CurrentCharacteristics.HasType(copy, CardType.Artifact));
        var servo = Assert.Single(Tokens(game.Alice));
        Assert.Equal("Servo Token", servo.Name);
        Assert.True(CurrentCharacteristics.HasType(servo, CardType.Artifact));
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnEnchantmentCopyGetsTheCopiedTrigger(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyPermanent(game, Festival, EnchantmentCopy, "2U");

        Assert.True(CurrentCharacteristics.HasType(copy, CardType.Enchantment));
        var tokens = Tokens(game.Alice);
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token => Assert.Equal("Kithkin Token", token.Name));
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ACreatureCopyGetsTheCopiedReplacement(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyPermanent(game, Ghoul, Clone, "3U");

        Assert.True(copy.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ACreatureTokenGetsTheCopiedReplacement(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyToken(game, Ghoul);

        Assert.True(copy.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AFaceDownCreatureHasNoPrintedReplacement(int seats)
    {
        using var game = Table(seats, top: Ghoul);
        var hidden = await Manifest(game, Ghoul);

        Assert.False(hidden.IsTapped); // CR 614.12, 708.2
        Assert.True(hidden.IsFaceDown);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnArtifactCopyGetsTheCopiedReplacement(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyPermanent(game, Diamond, Steel, "3");

        Assert.True(copy.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ALandCopyGetsTheCopiedReplacement(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyPermanent(game, Garden, LandCopy, "2U");

        Assert.True(CurrentCharacteristics.HasType(copy, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(copy, CardType.Enchantment));
        Assert.True(copy.IsTapped); // Copy Land's own entry ability does not tap it (CR 707.2, 614.12).
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnArtifactLandCopyGetsTheCopiedReplacement(int seats)
    {
        using var game = Table(seats);
        var copy = await CopyPermanent(game, Bridge, Steel, "3");

        Assert.True(CurrentCharacteristics.HasType(copy, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(copy, CardType.Artifact));
        Assert.True(copy.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ABridgeLosesItsAbilitiesAndKeepsItsArtifactType(int seats)
    {
        using var game = Table(seats);
        await Cast(game, game.Alice, Harbinger, "1UU");
        var bridge = await PlayLand(game, Bridge);

        Assert.True(CurrentCharacteristics.HasSubtype(bridge, CardSubtype.Island));
        Assert.True(CurrentCharacteristics.HasType(bridge, CardType.Artifact));
        Assert.False(bridge.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ACheckLandUsesTheOtherLandsCurrentType(int seats)
    {
        using var game = Table(seats);
        var mountain = Put(game, game.Alice, Mountain);
        var citadel = Put(game, game.Players.Last(), Citadel);
        await Cast(game, game.Alice, Seas, "1U", citadel);
        var without = await PlayLand(game, Fortress);
        Assert.True(CurrentCharacteristics.HasSubtype(citadel, CardSubtype.Island));
        Assert.True(without.IsTapped); // Another player's Island does not satisfy the condition.

        using var changed = Table(seats);
        var changedMountain = Put(changed, changed.Alice, Mountain);
        await Cast(changed, changed.Alice, Seas, "1U", changedMountain);
        var with = await PlayLand(changed, Fortress);

        Assert.False(CurrentCharacteristics.HasSubtype(mountain, CardSubtype.Island));
        Assert.True(CurrentCharacteristics.HasSubtype(changedMountain, CardSubtype.Island));
        Assert.False(with.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnIslandLosesItsRevealChoice(int seats)
    {
        using var control = Table(seats);
        var offered = control.Place(control.Alice, Island, ZoneType.Hand);
        var controlReveals = control.Record<CardRevealedEvent>();
        control.Script(control.Alice).QueueYesNo(true);
        Assert.False((await PlayLand(control, Town)).IsTapped);
        Assert.Same(offered, Assert.Single(controlReveals).Card);

        using var game = Table(seats);
        await Cast(game, game.Alice, Harbinger, "1UU");
        var island = game.Place(game.Alice, Island, ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        var town = await PlayLand(game, Town);

        Assert.True(CurrentCharacteristics.HasSubtype(town, CardSubtype.Island));
        Assert.False(town.IsTapped);
        Assert.Empty(reveals); // CR 305.7, 614.12: there was no reveal replacement to apply.
        Assert.Equal(ZoneType.Hand, island.Zone);
    }

    private static TestGame Table(int seats, string? top = null, [CallerMemberName] string method = "")
    {
        var repo = EmbeddedCardRepository.Shared;
        var names = SecondEffectEvidence.Declared.Where(caseGame => caseGame.Class == typeof(EntryAbilityGames)
                && caseGame.Method == method)
            .SelectMany(caseGame => caseGame.Helpers.Prepend(caseGame.Card)).Distinct(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(names);
        Assert.Empty(CardPlayability.RefusedIn(names, repo, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var alice = top is null ? seat : new TestSeat(Deck: [top, .. ScenarioKit.Library]);
        return new TestGame(alice, seat, carol: seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, playersGame: true);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static Permanent[] Tokens(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();

    private static async Task<Card> Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var card = await ScenarioKit.Cast(game, player, name, mana, targets);
        await game.ResolveAsync();
        return card;
    }

    private static async Task<Permanent> PlayLand(TestGame game, string name)
    {
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        return card;
    }

    private static async Task<Permanent> ReturnWithHarbinger(TestGame game, string name)
    {
        var land = Put(game, game.Alice, name);
        var harbinger = Put(game, game.Alice, Harbinger);
        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.Island));
        var oldLand = land.Ref;
        var oldHarbinger = harbinger.Ref;
        game.Script(game.Alice).QueueTargets([land, harbinger]);
        await Cast(game, game.Alice, Tribulation, "2U");
        Assert.Equal(ZoneType.Exile, land.Zone);
        Assert.Equal(ZoneType.Exile, harbinger.Zone);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(ZoneType.Battlefield, harbinger.Zone);
        Assert.NotEqual(oldLand, land.Ref);
        Assert.NotEqual(oldHarbinger, harbinger.Ref);
        return land;
    }

    private static void AssertCopy(TestGame game, Permanent copy, Permanent donor)
    {
        Assert.Equal(ZoneType.Battlefield, copy.Zone);
        Assert.Equal(donor.Name, game.Services.Effects.Compute(copy).Name); // CR 707.2
        Assert.Same(game.Alice, copy.Controller);
        Assert.False(donor.IsTapped);
    }

    private static async Task<Permanent> CopyPermanent(TestGame game, string model, string copier, string mana)
    {
        var donor = Put(game, game.Players.Last(), model);
        game.Script(game.Alice).QueueFromPile(donor);
        var copy = (Permanent)await Cast(game, game.Alice, copier, mana);
        AssertCopy(game, copy, donor);
        return copy;
    }

    private static async Task<Permanent> CopyToken(TestGame game, string model)
    {
        var donor = Put(game, game.Players.Last(), model);
        await Cast(game, game.Alice, Rite, "2UU", donor);
        var copy = Assert.Single(Tokens(game.Alice), token => token.Name == model);
        AssertCopy(game, copy, donor);
        return copy;
    }

    private static async Task<Permanent> Manifest(TestGame game, string name)
    {
        var top = (Permanent)game.Alice.Zones.Library.GetCards().First(card => card.Name == name);
        Assert.Same(top, game.Alice.Zones.Library.GetCards().First());
        var bear = Put(game, game.Alice, Bear);
        await Cast(game, game.Players.Last(), Shift, "1U", bear);
        Assert.Equal(ZoneType.Exile, bear.Zone);
        var hidden = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => !card.IsToken);
        Assert.Same(top, hidden); // The card under test, not another card of the library.
        Assert.True(CurrentCharacteristics.HasType(hidden, CardType.Creature));
        return hidden;
    }
}
