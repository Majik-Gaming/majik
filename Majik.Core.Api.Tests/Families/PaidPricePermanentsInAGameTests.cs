using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Dash, blitz, evoke and warp in real games: the price, what it brings as the permanent enters, and what happens at
/// the next end step (CR 702.74a, 702.109a, 702.152a, 702.185a).</summary>
[OwnCardRows("each card pays one keyword's price and is followed past the board a family game builds")]
public sealed class PaidPricePermanentsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Dash_HasHaste_AttacksAtOnce_AndReturnsToItsOwnersHandAtTheNextEndStep(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var scout = game.Place(you, "Mardu Scout", ZoneType.Hand);
        game.AddMana(you, "1R");
        Assert.Equal(["dash"], Ids(game, you, scout));

        await Cast(game, you, scout, "dash");

        var creature = (Creature)scout;
        Assert.Equal(AlternativePriceKeyword.Dash, creature.PricePaid);
        Assert.True(HasHaste(creature));

        await EndStep(game);

        Assert.Equal(ZoneType.Hand, scout.Zone);
        Assert.Same(you, scout.Owner);
        Assert.Null(creature.PricePaid);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warbringer_MakesOnlyItsControllersDashPriceCheaper(int seats)
    {
        // CR 601.2f, 702.109a: the dash price alone, and only of the player who controls Warbringer.
        using var game = Table(seats);
        var you = game.Alice;
        var forerunners = game.Place(you, "Kolaghan Forerunners", ZoneType.Hand);
        var jockey = game.Place(you, "Plasma Jockey", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Warbringer");
        game.AddMana(you, "R");
        Assert.Empty(Ids(game, you, forerunners));
        game.Leave(theirs, ZoneType.Graveyard);

        game.Place(you, "Warbringer");

        Assert.Equal(["dash"], Ids(game, you, forerunners));
        Assert.Empty(Ids(game, you, jockey));

        await Cast(game, you, forerunners, "dash");

        Assert.Equal(ZoneType.Battlefield, forerunners.Zone);
        Assert.Equal(0, you.ManaPool.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureCastForItsManaCost_HasNothingOfThePrice(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var scout = (Creature)game.Place(you, "Mardu Scout", ZoneType.Hand);
        game.AddMana(you, "RR");

        Assert.True(await game.CastAsync(you, scout));
        await game.ResolveAsync();

        Assert.Null(scout.PricePaid);
        Assert.False(HasHaste(scout));
        await EndStep(game);
        Assert.Equal(ZoneType.Battlefield, scout.Zone);
    }

    // CR 614.12, 702.109a, 702.152a: the entry is read with the price the spell was cast for, so what asks what the
    // creature will be as it enters sees the haste it arrives with. A copy of the spell carries the price (CR 707.10).
    [Theory]
    [InlineData("Mardu Scout", "dash", "1R", true)]
    [InlineData("Mardu Scout", "normal", "RR", false)]
    [InlineData("Mayhem Patrol", "blitz", "1R", true)]
    [InlineData("Mayhem Patrol", "normal", "1R", false)]
    public async Task TheHasteOfAPaidPrice_IsReadAsTheCreatureAndItsCopyEnter(string name, string id, string mana, bool haste)
    {
        using var game = Table(2);
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Hand);
        CopyWhenCast(game, card);
        var read = new Dictionary<Permanent, bool?>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) =>
            {
                if (move is { ToZone: ZoneType.Battlefield, Card: Permanent entrant } && entrant.Name == name)
                    read[entrant] = LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities)?.HasKeyword("Haste");
                return false;
            },
            (move, _) => move));
        game.AddMana(you, mana);

        await Cast(game, you, card, id);

        Assert.Equal(2, read.Count);
        Assert.All(read, entry =>
        {
            Assert.Equal(haste, entry.Value);
            Assert.Equal(haste, HasHaste((Creature)entry.Key));
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Dash_ThatLeftAndCameBack_Stays(int seats)
    {
        // CR 400.7: the returned card is a new object the price was never paid for.
        using var game = Table(seats);
        var you = game.Alice;
        var scout = game.Place(you, "Mardu Scout", ZoneType.Hand);
        game.AddMana(you, "1R");
        await Cast(game, you, scout, "dash");

        await Blink(game, you, scout);
        await EndStep(game);

        Assert.Equal(ZoneType.Battlefield, scout.Zone);
        Assert.False(HasHaste((Creature)scout));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Dash_TakenByAnOpponent_KeepsHasteAndReturnsToItsOwner(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var scout = game.Place(you, "Mardu Scout", ZoneType.Hand);
        game.AddMana(you, "1R");
        await Cast(game, you, scout, "dash");

        ((Creature)scout).ChangeController(game.Bob);
        Assert.True(HasHaste((Creature)scout));
        await EndStep(game);

        Assert.Equal(ZoneType.Hand, scout.Zone);
        Assert.Contains(scout, you.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Blitz_HasHaste_IsSacrificedAtTheNextEndStep_AndItsControllerDraws(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var patrol = (Creature)game.Place(you, "Mayhem Patrol", ZoneType.Hand);
        game.AddMana(you, "1R");
        await Cast(game, you, patrol, "blitz");

        Assert.True(HasHaste(patrol));
        var hand = you.Zones.Hand.Count;

        await EndStep(game);

        Assert.Equal(ZoneType.Graveyard, patrol.Zone);
        Assert.Equal(hand + 1, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Blitz_ThatDiesForAnyReason_Draws(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var patrol = game.Place(you, "Mayhem Patrol", ZoneType.Hand);
        game.AddMana(you, "1R");
        await Cast(game, you, patrol, "blitz");
        var hand = you.Zones.Hand.Count;

        await Bolt(game, game.Bob, patrol);

        Assert.Equal(ZoneType.Graveyard, patrol.Zone);
        Assert.Equal(hand + 1, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Blitz_TakenByAnOpponent_IsNotSacrificed_AndItsNewControllerDraws(int seats)
    {
        // CR 603.7d, 701.21a: the caster's delayed trigger can't sacrifice what they don't control.
        using var game = Table(seats);
        var you = game.Alice;
        var patrol = (Creature)game.Place(you, "Mayhem Patrol", ZoneType.Hand);
        game.AddMana(you, "1R");
        await Cast(game, you, patrol, "blitz");
        patrol.ChangeController(game.Bob);

        await EndStep(game);
        Assert.Equal(ZoneType.Battlefield, patrol.Zone);

        var (yours, theirs) = (you.Zones.Hand.Count, game.Bob.Zones.Hand.Count);
        await Bolt(game, you, patrol);
        Assert.Equal(theirs + 1, game.Bob.Zones.Hand.Count);
        Assert.Equal(yours, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task Evoke_SacrificesItBesideItsEntryAbility_InTheOrderItsControllerPicks(int seats, bool sacrificeFirst)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var drifter = game.Place(you, "Mulldrifter", ZoneType.Hand);
        game.AddMana(you, "2U");
        var ordered = false;
        game.Script(you).QueueTriggerOrder(triggers =>
        {
            Assert.Equal(2, triggers.Count);
            ordered = true;
            return [.. triggers.OrderBy(t => (t is TriggeredAbility { KeywordName: "Evoke" }) == sacrificeFirst)];
        });
        var hand = you.Zones.Hand.Count;

        await Cast(game, you, drifter, "evoke");

        Assert.True(ordered);
        Assert.Equal(ZoneType.Graveyard, drifter.Zone);
        Assert.Equal(hand - 1 + 2, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Evoke_TakenBeforeTheSacrifice_IsSacrificedByItsNewController(int seats)
    {
        // "Its controller sacrifices it": whoever controls it as the trigger resolves.
        using var game = Table(seats);
        var you = game.Alice;
        var drifter = (Creature)game.Place(you, "Mulldrifter", ZoneType.Hand);
        game.AddMana(you, "2U");
        var taken = false;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>(e =>
        {
            if (taken || e.Ability is not TriggeredAbility { KeywordName: "Evoke" }) return;
            taken = true;
            drifter.ChangeController(game.Bob);
        });

        await Cast(game, you, drifter, "evoke");

        Assert.True(taken);
        Assert.Equal(ZoneType.Graveyard, drifter.Zone);
        Assert.Contains(drifter, you.Zones.Graveyard.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warp_IsExiled_AndMayBeCastOnALaterTurnForItsManaCostOnly(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var colossus = game.Place(you, "Bygone Colossus", ZoneType.Hand);
        game.AddMana(you, "3");
        await Cast(game, you, colossus, "warp");
        Assert.Equal(ZoneType.Battlefield, colossus.Zone);

        await EndStep(game);

        Assert.Equal(ZoneType.Exile, colossus.Zone);
        game.AddMana(you, "9");
        Assert.Empty(Ids(game, you, colossus));

        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(you, "9");
        Assert.Empty(Ids(game, you, colossus)); // a creature, at sorcery timing

        game.SetTurn(you, turn: 3);
        game.AddMana(you, "9");
        var id = Assert.Single(Ids(game, you, colossus));
        await Cast(game, you, colossus, id);
        Assert.Null(((Creature)colossus).PricePaid);
        await EndStep(game);
        Assert.Equal(ZoneType.Battlefield, colossus.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warp_ThatDiedFirst_HasNoPermission(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var hound = game.Place(you, "Codecracker Hound", ZoneType.Hand);
        game.AddMana(you, "2U");
        await Cast(game, you, hound, "warp");
        await Bolt(game, game.Bob, hound);
        await EndStep(game);

        Assert.Equal(ZoneType.Graveyard, hound.Zone);
        game.SetTurn(you, turn: 3);
        game.AddMana(you, "9UU");
        Assert.Empty(Ids(game, you, hound));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warp_ReturnedToHand_MayBeWarpedAgain(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var colossus = game.Place(you, "Bygone Colossus", ZoneType.Hand);
        game.AddMana(you, "3");
        await Cast(game, you, colossus, "warp");

        game.Services.Zones.MoveCard(colossus, ZoneType.Battlefield, ZoneType.Hand);
        game.AddMana(you, "3");
        await Cast(game, you, colossus, "warp");
        await EndStep(game);

        Assert.Equal(ZoneType.Exile, colossus.Zone);
    }

    [Theory]
    [InlineData(2, "Tenacious Underdog", "2BB", 2, 0)]
    [InlineData(4, "Tenacious Underdog", "2BB", 2, 0)]
    [InlineData(2, "Sabin, Master Monk", "2RR", 0, 1)]
    [InlineData(4, "Sabin, Master Monk", "2RR", 0, 1)]
    public async Task ABlitzCardInTheGraveyard_IsCastForItsBlitzPriceAlone(
        int seats, string name, string mana, int life, int discarded)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var card = (Creature)game.Place(you, name, ZoneType.Graveyard);
        var spare = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(you, mana + "RRRBBB");
        var offer = Assert.Single(Offers(game, you, card));
        Assert.Equal("graveyard-blitz", offer.PermissionOfferId);
        var startingLife = you.LifeTotal;
        var hand = you.Zones.Hand.Count;

        Assert.True(await game.ActAsync(you, offer));
        await game.ResolveAsync();

        Assert.Equal(AlternativePriceKeyword.Blitz, card.PricePaid);
        Assert.Equal(startingLife - life, you.LifeTotal);
        Assert.Equal(discarded == 0 ? ZoneType.Hand : ZoneType.Graveyard, spare.Zone);
        Assert.True(HasHaste(card));
        await EndStep(game);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(hand - discarded + 1, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardWithAGraveyardWarp_IsWarpedFromTheGraveyard_ThenExiled(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var culler = (Creature)game.Place(you, "Timeline Culler", ZoneType.Graveyard);
        game.AddMana(you, "B");
        var offer = Assert.Single(Offers(game, you, culler));
        Assert.Equal("graveyard-warp", offer.PermissionOfferId);
        var life = you.LifeTotal;

        Assert.True(await game.ActAsync(you, offer));
        await game.ResolveAsync();

        Assert.Equal(life - 2, you.LifeTotal);
        Assert.Equal(AlternativePriceKeyword.Warp, culler.PricePaid);
        await EndStep(game);
        Assert.Equal(ZoneType.Exile, culler.Zone);
    }

    [Theory]
    [InlineData("Mardu Scout", "dash")]
    [InlineData("Mayhem Patrol", "blitz")]
    public async Task ACopyOfTheSpell_WasPaidForTheSameWay(string name, string id)
    {
        // CR 707.10: what was decided and paid goes to the copy; its token has what the price brings.
        using var game = Table(2);
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "1R");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, card), o => o.PermissionOfferId == id)));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.GetAll().OfType<Spell>().Single(), game.Bob);

        await game.ResolveAsync();

        var token = Assert.Single(game.Bob.Zones.Battlefield.GetCards().OfType<Creature>(), c => c.IsToken);
        Assert.Equal(((Creature)card).PricePaid, token.PricePaid);
        Assert.True(HasHaste(token));
        await EndStep(game);
        Assert.NotEqual(ZoneType.Battlefield, token.Zone);
        Assert.NotEqual(ZoneType.Battlefield, card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfASurgedSpell_KnowsSurgeWasPaid(int seats)
    {
        // CR 707.10, 702.117a. No playable permanent asks whether surge was paid, so the fact itself is read.
        using var game = Table(seats);
        var you = game.Alice;
        var freerunner = (Creature)game.Place(you, "Goblin Freerunner", ZoneType.Hand);
        var opt = game.Place(you, "Opt", ZoneType.Hand);
        game.AddMana(you, "U");
        Assert.True(await game.CastAsync(you, opt));
        await game.ResolveAsync();
        game.AddMana(you, "1R");

        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, freerunner), o => o.AlternativeCost is not null)));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.GetAll().OfType<Spell>().Single(), game.Bob);
        await game.ResolveAsync();

        Assert.True(freerunner.WasCastForSurge);
        Assert.True(Assert.Single(game.Bob.Zones.Battlefield.GetCards().OfType<Creature>(), c => c.IsToken).WasCastForSurge);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfASpellCastForItsMadnessCost_KnowsItWasPaid(int seats)
    {
        // CR 707.10, 702.35a. No playable permanent asks whether madness was paid, so the fact itself is read.
        using var game = Table(seats);
        var you = game.Alice;
        var rootwalla = (Creature)game.Place(you, "Basking Rootwalla", ZoneType.Hand);
        var rot = game.Place(you, "Mind Rot", ZoneType.Hand);
        game.Script(you).OtherDeclarativeYesNoAnswer = static _ => true;
        game.Script(you).OtherOptionalAnswer = static () => true;
        game.Script(you).QueueMode(0);
        game.AddMana(you, "2B");
        CopyWhenCast(game, rootwalla);

        Assert.True(await game.CastAsync(you, rot, you));
        await game.ResolveAsync();

        Assert.True(rootwalla.WasCastForMadnessCost);
        Assert.True(Assert.Single(game.Bob.Zones.Battlefield.GetCards().OfType<Creature>(), c => c.IsToken).WasCastForMadnessCost);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PerigeeBeckoner_Warped_ItsGrantReturnsTheCreatureThatDies(int seats)
    {
        // CR 603.10a: the granted trigger looks back at what the creature had as it died.
        using var game = Table(seats);
        var you = game.Alice;
        var bears = game.Place(you, "Grizzly Bears");
        var beckoner = game.Place(you, "Perigee Beckoner", ZoneType.Hand);
        game.AddMana(you, "1B");
        game.Script(you).QueueTargets([bears]);
        await Cast(game, you, beckoner, "warp");

        await Bolt(game, game.Bob, bears);

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.True(((Permanent)bears).IsTapped);
    }

    // CR 702.74a: evoked with a card from the hand, each of the built-in decks' elementals has its own entry ability and
    // is then sacrificed.
    [Theory]
    [InlineData("Solitude", "Savannah Lions", 2)]
    [InlineData("Solitude", "Savannah Lions", 4)]
    [InlineData("Endurance", "Grizzly Bears", 2)]
    [InlineData("Endurance", "Grizzly Bears", 4)]
    public async Task Evoke_WithACardFromTheHand_RunsItsEntryAbility_ThenIsSacrificed(string name, string pitched, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var elemental = game.Place(you, name, ZoneType.Hand);
        var card = game.Place(you, pitched, ZoneType.Hand);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var buried = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(you).QueueTargets([name == "Endurance" ? game.Bob : bears]);

        await Cast(game, you, elemental, $"evoke:{card.InstanceId}");

        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Equal(ZoneType.Graveyard, elemental.Zone);
        Assert.Equal(name == "Solitude" ? ZoneType.Exile : ZoneType.Battlefield, bears.Zone);
        Assert.Equal(name == "Endurance" ? ZoneType.Library : ZoneType.Graveyard, buried.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warp_PaidWithAGrantedConvoke_IsStillExiledAtTheNextEndStep(int seats)
    {
        // Chief Engineer gives the artifact convoke: the creature it taps is a payment that records no resolution choice.
        using var game = Table(seats);
        var you = game.Alice;
        var chief = game.Place(you, "Chief Engineer");
        var colossus = game.Place(you, "Bygone Colossus", ZoneType.Hand);
        game.AddMana(you, "2");
        game.Script(you).QueueChoice(_ => [chief]);

        await Cast(game, you, colossus, "warp");

        Assert.True(((Permanent)chief).IsTapped);
        Assert.Equal(AlternativePriceKeyword.Warp, ((Creature)colossus).PricePaid);
        await EndStep(game);
        Assert.Equal(ZoneType.Exile, colossus.Zone);
    }

    // The haste and the draw are the permanent's abilities; the end step was set up by the spell (CR 603.7d, 613.1f).
    [Theory]
    [InlineData("Mardu Scout", "dash", "1R", ZoneType.Hand, 2)]
    [InlineData("Mardu Scout", "dash", "1R", ZoneType.Hand, 4)]
    [InlineData("Plasma Jockey", "blitz", "2R", ZoneType.Graveyard, 2)]
    [InlineData("Plasma Jockey", "blitz", "2R", ZoneType.Graveyard, 4)]
    public async Task APaidCreatureThatLostItsAbilities_HasNoHasteOrDraw_AndStillGoesAtTheEndStep(
        string name, string id, string mana, ZoneType ends, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        await Cast(game, you, card, id);
        var elk = game.Place(you, "Kenrith's Transformation", ZoneType.Hand);
        game.AddMana(you, "1G");
        Assert.True(await game.CastAsync(you, elk, card));
        await game.ResolveAsync();
        Assert.False(HasHaste((Creature)card));
        var hand = you.Zones.Hand.GetCards().Count();

        await EndStep(game);

        Assert.Equal(ends, card.Zone);
        Assert.Equal(ends == ZoneType.Hand ? hand + 1 : hand, you.Zones.Hand.GetCards().Count());
    }

    // CR 702.185a: only a warped permanent is exiled, so a countered warp spell leaves nothing to cast later.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warp_Countered_GoesToTheGraveyard_WithNoPermission(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var colossus = game.Place(you, "Bygone Colossus", ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(you, "3");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, colossus), cast => cast.PermissionOfferId == "warp")));
        game.AddMana(game.Bob, "UU");

        Assert.True(await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, colossus.Zone);
        await EndStep(game);
        game.SetTurn(you, turn: 3);
        game.AddMana(you, "9");
        Assert.Empty(Ids(game, you, colossus));
    }

    // CR 513.2: an "at the beginning of the next end step" ability made during an end step waits for the next one.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APricePaidAfterTheEndStepBegan_WaitsForTheNextTurnsEndStep(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var colossus = game.Place(you, "Bygone Colossus", ZoneType.Hand);
        game.Place(you, "Shimmer Myr");
        await EndStep(game);
        game.AddMana(you, "3");

        await Cast(game, you, colossus, "warp");

        Assert.Equal(ZoneType.Battlefield, colossus.Zone);
        game.SetTurn(game.Bob, turn: 2);
        await EndStep(game);
        Assert.Equal(ZoneType.Exile, colossus.Zone);
    }

    // CR 702.185a: the card may be cast after the turn it was exiled on has ended, also by one who could cast it at once.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Warp_TheExiledCard_IsNotCastOnTheSameTurn_EvenWithFlash(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.Place(you, "Shimmer Myr");
        var colossus = game.Place(you, "Bygone Colossus", ZoneType.Hand);
        game.AddMana(you, "3");
        await Cast(game, you, colossus, "warp");
        await EndStep(game);
        Assert.Equal(ZoneType.Exile, colossus.Zone);
        game.AddMana(you, "9");

        Assert.Empty(Offers(game, you, colossus));

        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(you, "9");
        Assert.Single(Offers(game, you, colossus));
    }

    private static void CopyWhenCast(TestGame game, ICard card)
    {
        var copied = false;
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (copied || !ReferenceEquals(cast.Spell.Card, card)) return;
            copied = true;
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Spell)cast.Spell, game.Bob);
        });
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        var game = new TestGame(seat, seat, extra, dave: extra);
        game.SetTurn(game.Alice);
        return game;
    }

    private static PriorityAction.CastSpell[] Offers(TestGame game, Player player, ICard card) =>
        [.. OfferedPriorityActions.For(game.Context(player)).OfType<PriorityAction.CastSpell>()
            .Where(cast => ReferenceEquals(cast.Card, card))];

    // The ways offered beside the mana cost from hand, and every way elsewhere.
    private static string[] Ids(TestGame game, Player player, ICard card) =>
        [.. Offers(game, player, card).Select(cast => cast.PermissionOfferId)
            .Where(id => card.Zone != ZoneType.Hand || id is not (null or "normal")).Select(id => id ?? "normal")];

    private static async Task Cast(TestGame game, Player player, ICard card, string id)
    {
        var offer = Assert.Single(Offers(game, player, card), cast => (cast.PermissionOfferId ?? "normal") == id);
        Assert.True(await game.ActAsync(player, offer));
        await game.ResolveAsync();
    }

    private static bool HasHaste(Creature creature) =>
        creature.HasEffectiveKeyword("Haste");

    private static async Task EndStep(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    private static async Task Bolt(TestGame game, Player caster, ICard target)
    {
        var bolt = game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, bolt, target));
        await game.ResolveAsync();
    }

    private static async Task Blink(TestGame game, Player caster, ICard target)
    {
        var shift = game.Place(caster, "Cloudshift", ZoneType.Hand);
        game.AddMana(caster, "W");
        Assert.True(await game.CastAsync(caster, shift, target));
        await game.ResolveAsync();
    }
}
