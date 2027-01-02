using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 118.9 / 601.2b / 601.2h — every card with a printed alternative cost,
/// cast for it in a real game: not offered without what it takes, offered with
/// it, paid as the spell is cast with no mana, and resolved.
/// </summary>
[PlaysFamily(AlternativeCastPriceFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class AlternativeCastPriceInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly WholeLineFamily Family = new AlternativeCastPriceFamily();

    public static bool Selects(CardEntity row) => PriceOf(row.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new AlternativeCastPriceInAGameTests().PlaysThePrintedPrice(name));

    private static PrintedAlternativeCostSpec? PriceOf(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities
            .OfType<AlternativeCastPriceDef>().SingleOrDefault()?.Price;

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task PlaysThePrintedPrice(string name)
    {
        foreach (var seats in new[] { 2, 4 }) await Play(name, seats);
        foreach (var reduction in NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Abilities.OfType<CostModifierDef>()
                     .Where(modifier => modifier.PaidPrice is not null))
            foreach (var seats in new[] { 2, 4 }) await PlayReduction(name, reduction, seats);
    }

    // CR 601.2f. "Dash costs you pay cost {2} less": a second copy is cast for its price beside the one that reduces it.
    private static async Task PlayReduction(string name, CostModifierDef reduction, int seats)
    {
        var price = PriceOf(name)!;
        Assert.Equal(price.Keyword, reduction.PaidPrice);
        Assert.True(price.Mana.Generic >= reduction.Generic);
        var left = ManaCost.Parse(price.Mana.ToBraceString().Replace(
            $"{{{price.Mana.Generic}}}", price.Mana.Generic == reduction.Generic ? "" : $"{{{price.Mana.Generic - reduction.Generic}}}",
            StringComparison.Ordinal));
        using var game = NewGame(seats, playersGame: false);
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, left.ToBraceString());
        Assert.Empty(Offers(game, card, price.Keyword));

        game.Place(you, name);
        var way = Assert.Single(Offers(game, card, price.Keyword));
        Assert.True(await game.ActAsync(you, Action(way)), string.Join(" ", game.Script(you).ActionsReversed));

        Assert.Equal(0, you.ManaPool.Total);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
    }

    internal static bool PlaysPrice(CardEntity card, PrintedLine line) => Selects(card) && Family.Read(card, line) is not null;

    internal static async Task Play(string name, int seats, bool playersGame = false, int? damage = null)
    {
        var price = PriceOf(name)!;
        using var game = NewGame(seats, playersGame);
        Table.Count();
        var you = game.Alice;
        var turn = price.Turn == AlternativeCostTurn.NotYours ? game.Bob : you;
        game.SetTurn(turn);
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Sol Ring");
        var card = game.Place(you, name, ZoneType.Hand);
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        if (face.Spell?.Targets.Any(target => target.Filter is Targeting.SpellSelector) == true)
            game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        if (face.Spell?.Effect is EffectDef.Modal modal) game.Script(you).QueueModes([.. Enumerable.Range(0, modal.Min)]);
        // A counter that asks to be paid for: the opponent declines.
        game.Script(game.Bob).OtherDeclarativeYesNoAnswer = static _ => false;
        // A "may" of the permanent the price was paid for: its target is chosen first and the may is decided as it
        // resolves (CR 603.3d).
        game.Script(you).OtherOptionalAnswer = static () => true;

        // Fund the mana independently so the refusal below tests the missing material.
        if (price.Keyword is not AlternativePriceKeyword.Spectacle && !price.Mana.IsZero)
            game.AddMana(you, price.Mana.HybridResolutions()[0].ToBraceString());

        // What looks right and does not pay: the opponent's permanents, a card of
        // another colour.
        var takesAnyCard = price.Parts.Any(part => part.FromHand && part.Filter == new AlternativeCostFilter());
        foreach (var part in price.Parts)
        {
            if (!part.FromHand) game.Place(game.Bob, Material(part));
            else if (part.Filter.Color is { } color && !takesAnyCard)
                game.Place(you, color == ManaColor.Blue ? "Lightning Bolt" : "Opt", ZoneType.Hand);
        }
        if (price.ControlsSubtype is { } theirs) game.Place(game.Bob, theirs.ToString());
        if (price.Parts.Count > 0 || price.ControlsSubtype is not null) Assert.Empty(Offers(game, card, price.Keyword));

        if (price.MinimumBattlefieldCreatures is { } minimum)
        {
            // There is already one on the opponent's battlefield (CR 109.4).
            for (var i = 1; i < minimum - 1; i++)
                game.Place(game.Players[i % game.Players.Count], "Grizzly Bears");
            Assert.Empty(Offers(game, card, price.Keyword));
            game.Place(you, "Grizzly Bears");
        }
        if (price.ControlsSubtype is { } yours) game.Place(you, yours.ToString());
        var paid = new List<(Card Card, ZoneType To)>();
        Card? named = null;
        foreach (var part in price.Parts)
        {
            for (var i = 0; i < part.Count; i++)
            {
                if (price.Parts.Count == 1 && part.Count > 1 && i == part.Count - 1)
                    Assert.Empty(Offers(game, card, price.Keyword));
                var material = game.Place(you, Material(part), part.FromHand ? ZoneType.Hand : ZoneType.Battlefield);
                if (material is Permanent { Zone: ZoneType.Battlefield } land && land.HasType(CardType.Land)) land.Tap();
                paid.Add((material, Destination(part.Action)));
            }
        }
        // Each card that can be named is its own way to cast: two of them, and
        // the one named is the one exiled.
        if (price.NamedPart is { } part1) named = game.Place(you, Material(part1), ZoneType.Hand);

        if (price.Turn != AlternativeCostTurn.Any)
        {
            game.SetTurn(price.Turn == AlternativeCostTurn.NotYours ? you : game.Bob);
            Assert.Empty(Offers(game, card));
            game.SetTurn(turn);
        }

        if (price.Keyword == AlternativePriceKeyword.Spectacle)
        {
            game.AddMana(you, price.Mana.ToBraceString());
            Assert.Empty(Offers(game, card, price.Keyword));
            you.LoseLife(1);
            Assert.Empty(Offers(game, card, price.Keyword));
            var opponent = game.Players[^1];
            // CR 702.137a: damage and paying life both count even after recovery.
            var lifeBefore = opponent.LifeTotal;
            if (seats == 2)
            {
                using var scope = game.Game.EnterScope();
                Fx.PayLife(opponent, 1);
            }
            else
            {
                await ScenarioKit.Cast(game, you, "Shock", "R", opponent);
                await game.ResolveAsync();
            }
            Assert.True(opponent.LifeTotal < lifeBefore);
            opponent.GainLife(lifeBefore - opponent.LifeTotal);
            if (card.HasType(CardType.Sorcery))
            {
                game.SetTurn(you, StepStateType.Upkeep);
                Assert.Empty(Offers(game, card, price.Keyword));
                game.SetTurn(you);
            }
        }

        if (price.Keyword == AlternativePriceKeyword.Surge)
        {
            Assert.Empty(Offers(game, card, price.Keyword));
            // CR 702.117a. Another cast counts even after it resolved.
            if (face.Spell?.Targets.Any(target => target.Filter is Targeting.SpellSelector) != true)
            {
                await ScenarioKit.Cast(game, you, "Opt", "U");
                await game.ResolveAsync();
            }
            else await ScenarioKit.Cast(game, you, "Opt", "U");
        }
        if (price.Keyword == AlternativePriceKeyword.Sneak)
        {
            Assert.Empty(Offers(game, card, price.Keyword));
            LiveAttack.Declare(you, game.Players[^1], (Permanent)Assert.Single(paid).Card);
            LiveAttack.NoBlocks(you);
            game.SetTurn(you, StepStateType.DeclareBlockers);
        }
        if (price.Keyword is AlternativePriceKeyword.Freerunning or AlternativePriceKeyword.Prowl)
        {
            game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            var attacker = (Permanent)game.Place(you, "Woodland Changeling");
            Assert.Empty(Offers(game, card, price.Keyword));
            Assert.Equal(2, DamageFunnel.Deal(game.Players[^1], 2, attacker, combat: true, events: game.Services.EventBus));
            game.SetTurn(you, StepStateType.PostCombatMain);
        }

        var offers = Offers(game, card, price.Keyword);
        var way = named is null ? Assert.Single(offers) : Assert.Single(offers, o => o.Alternative switch
        {
            PrintedAlternativeCost printed => ReferenceEquals(printed.NamedCard, named),
            _ => false,
        });
        if (price.Keyword is not null) Assert.Equal(price.Mana, way.ManaCost);
        if (named is not null)
        {
            Assert.Equal(2, offers.Length);
            paid = [(named, ZoneType.Exile)];
        }

        var moves = new List<CardMovedEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        var hits = damage is not null ? game.Record<DamageDealtEvent>() : null;
        var life = you.LifeTotal;

        Assert.True(await game.ActAsync(you, Action(way)), string.Join(" ", game.Script(you).ActionsReversed));

        // CR 601.2h — all of it is paid before the spell resolves.
        Assert.Equal(life - price.Life, you.LifeTotal);
        foreach (var (given, to) in paid)
        {
            Assert.Equal(to, given.Zone);
            Assert.Contains(moves, move => ReferenceEquals(move.Card, given) && move.ToZone == to);
        }
        Assert.Equal(paid.Count, moves.Count(move => !ReferenceEquals(move.Card, card)));
        if (hits is not null) Assert.Empty(hits);

        if (face.Spell?.Effect is EffectDef.OptionalHandRedraw)
        {
            foreach (var player in game.Players)
            {
                game.Place(player, "Forest", ZoneType.Hand);
                foreach (var land in ScenarioKit.Library.Take(7)) game.Place(player, land, ZoneType.Library);
                game.Script(player).QueueYesNo(player == you || player == game.Players[^1]);
            }
        }

        await game.ResolveAsync();

        if (face.Spell?.Effect is EffectDef.OptionalHandRedraw)
            foreach (var player in game.Players)
                Assert.Equal(player == you || player == game.Players[^1] ? 7 : 1, player.Zones.Hand.Count);

        if (hits is not null)
        {
            var hit = Assert.Single(hits);
            Assert.Equal(damage, hit.Amount);
            Assert.Same(target, hit.TargetCard);
            Assert.Same(card, hit.SourceCard);
        }
        Assert.NotEqual(ZoneType.Hand, card.Zone);
        Assert.NotEqual(ZoneType.Stack, card.Zone);
        if (price.Keyword == AlternativePriceKeyword.Sneak && card is Permanent permanent)
        {
            Assert.True(permanent.IsTapped);
            Assert.Same(game.Players[^1], LiveAttack.DefenderOf(permanent));
        }
    }

    private static TestGame NewGame(int seats, bool playersGame)
    {
        var seat = new TestSeat(Deck: ["Island", "Swamp", "Forest", "Plains"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, playersGame: playersGame);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ReturningTwoTappedIslandsStillPaysAnAdjustedPriceWhenTheSpellIsCountered(int seats, bool reduced)
    {
        // CR 118.9c-d, 601.2f-h: the price changes neither mana value nor what a countered cast already paid.
        using var game = NewGame(seats, playersGame: false);
        var (you, foe) = (game.Alice, game.Players[^1]);
        game.SetTurn(you);
        game.Place(foe, "Sphere of Resistance");
        var islands = new[] { "Tropical Island", "Underground Sea" }
            .Select(name => (Permanent)game.Place(you, name)).ToArray();
        foreach (var land in islands) land.Tap();
        var card = game.Place(you, "Gush", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        Assert.Empty(Offers(game, card));
        if (reduced) game.Place(you, "Goblin Electromancer");
        else game.AddMana(you, "1");

        Assert.True(await game.ActAsync(you, Action(Assert.Single(Offers(game, card)))));
        Assert.All(islands, land => Assert.Contains(land, you.Zones.Hand.CardsView));
        Assert.True(you.ManaPool.IsEmpty);
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Equal(5, SpellManaValue.Of(spell));
        await ScenarioKit.Cast(game, foe, "Counterspell", "1UU", spell);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.All(islands, land => Assert.Contains(land, you.Zones.Hand.CardsView));
        Assert.Empty(draws);
    }

    private static CastOption[] Offers(TestGame game, Card card, AlternativePriceKeyword? keyword = null)
    {
        var context = game.Context();
        var dryRun = new OfferDryRun(context, game.Services.Effects);
        return [.. CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, card) && (keyword switch
            {
                { } value when TurnCastPrice.Of(value) is { } row => way.Kind == row.Kind,
                _ => way.Alternative is PrintedAlternativeCost,
            }))
            .Select(dryRun.Offer).OfType<CastOption>()];
    }

    private static PriorityAction.CastSpell Action(CastOption option) =>
        new(option.Card, [], AlternativeCost: option.Alternative) { PermissionOfferId = option.Id };

    private static ZoneType Destination(AlternativeCostAction action) => action switch
    {
        AlternativeCostAction.ExileFromHand => ZoneType.Exile,
        AlternativeCostAction.ReturnToHand => ZoneType.Hand,
        _ => ZoneType.Graveyard,
    };

    /// <summary>A card of the kind the part names.</summary>
    private static string Material(AlternativeCostPart part)
    {
        var filter = part.Filter;
        if (filter.Subtypes.Count == 1)
            return (filter.Subtypes[0], filter.Basic) switch
            {
                (CardSubtype.Mountain, false) => "Taiga",
                (CardSubtype.Plains, false) => "Savannah",
                (CardSubtype.Island, false) => "Tropical Island",
                _ => filter.Subtypes[0].ToString(),
            };
        if (filter.Basic) return "Island";
        var creature = filter.Type == CardType.Creature;
        return filter.Color switch
        {
            ManaColor.White => creature ? "Savannah Lions" : "Healing Salve",
            ManaColor.Blue => creature ? "Merfolk of the Pearl Trident" : "Opt",
            ManaColor.Black => creature ? "Walking Corpse" : "Dark Ritual",
            ManaColor.Red => creature ? "Goblin Piker" : "Lightning Bolt",
            ManaColor.Green => creature ? "Llanowar Elves" : "Giant Growth",
            _ => creature ? "Grizzly Bears" : "Forest",
        };
    }

    /// <summary>The game above asks the definition what to pay. This is what the cards say, written by hand: the mana and
    /// life, what must be controlled, then each part.</summary>
    [Theory]
    [InlineData("Blade Juggler", "2B mana, 0 life")]
    [InlineData("Dead Revels", "1B mana, 0 life")]
    [InlineData("Endurance", "0 mana, 0 life; ExileFromHand 1 Green")]
    [InlineData("Hackrobat", "BR mana, 0 life")]
    [InlineData("Light Up the Stage", "R mana, 0 life")]
    [InlineData("Skewer the Critics", "R mana, 0 life")]
    [InlineData("Spikewheel Acrobat", "2R mana, 0 life")]
    [InlineData("Cave-In", "0 mana, 0 life; ExileFromHand 1 Red")]
    [InlineData("Dark Triumph", "0 mana, 0 life, with Swamp; Sacrifice 1 Creature")]
    [InlineData("Daze", "0 mana, 0 life; ReturnToHand 1 Island")]
    [InlineData("Delraich", "0 mana, 0 life; Sacrifice 3 Black Creature")]
    [InlineData("Demon of Death's Gate", "0 mana, 6 life; Sacrifice 3 Black Creature")]
    [InlineData("Downhill Charge", "0 mana, 0 life; Sacrifice 1 Mountain")]
    [InlineData("Ensnare", "0 mana, 0 life; ReturnToHand 2 Island")]
    [InlineData("Fieldmist Borderpost", "1 mana, 0 life; ReturnToHand 1 Basic Land")]
    [InlineData("Fireblast", "0 mana, 0 life; Sacrifice 2 Mountain")]
    [InlineData("Firewild Borderpost", "1 mana, 0 life; ReturnToHand 1 Basic Land")]
    [InlineData("Flare of Denial", "0 mana, 0 life; Sacrifice 1 Nontoken Blue Creature")]
    [InlineData("Flare of Duplication", "0 mana, 0 life; Sacrifice 1 Nontoken Red Creature")]
    [InlineData("Foil", "0 mana, 0 life; Discard 1 Island; Discard 1")]
    [InlineData("Force of Will", "0 mana, 1 life; ExileFromHand 1 Blue")]
    [InlineData("Fury of the Horde", "0 mana, 0 life; ExileFromHand 2 Red")]
    [InlineData("Mistvein Borderpost", "1 mana, 0 life; ReturnToHand 1 Basic Land")]
    [InlineData("Pulverize", "0 mana, 0 life; Sacrifice 2 Mountain")]
    [InlineData("Rouse", "0 mana, 2 life, with Swamp")]
    [InlineData("Snapback", "0 mana, 0 life; ExileFromHand 1 Blue")]
    [InlineData("Snuff Out", "0 mana, 4 life, with Swamp")]
    [InlineData("Thwart", "0 mana, 0 life; ReturnToHand 3 Island")]
    [InlineData("Veinfire Borderpost", "1 mana, 0 life; ReturnToHand 1 Basic Land")]
    [InlineData("Vine Dryad", "0 mana, 0 life; ExileFromHand 1 Green")]
    [InlineData("Wildfield Borderpost", "1 mana, 0 life; ReturnToHand 1 Basic Land")]
    public void ThePriceIsThePrintedOne(string name, string printed)
    {
        var price = PriceOf(name)!;
        var parts = price.Parts.Select(part => string.Join(" ", new[]
        {
            part.Action.ToString(), part.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            part.Filter.Nontoken ? "Nontoken" : null, part.Filter.Basic ? "Basic" : null,
            part.Filter.Color?.ToString(), part.Filter.Type?.ToString(),
            part.Filter.Subtypes.Count > 0 ? string.Join("/", part.Filter.Subtypes) : null,
        }.OfType<string>()));
        var mana = price.Mana.ToString() is { Length: > 0 } text ? text : "0";
        var first = $"{mana} mana, {price.Life} life" + (price.ControlsSubtype is { } with ? $", with {with}" : "");

        Assert.Equal(printed, string.Join("; ", parts.Prepend(first)));
        Assert.Equal(AlternativeCostTurn.Any, price.Turn);
    }

    [Theory]
    [InlineData("Flare of Denial", "Merfolk of the Pearl Trident")]
    [InlineData("Flare of Duplication", "Goblin Piker")]
    public void AToken_DoesNotPayForANontokenSacrifice(string name, string creature)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        var token = game.Place(game.Alice, creature);
        ((Permanent)token).MarkAsToken();

        Assert.Empty(Offers(game, card));

        game.Place(game.Alice, creature);
        Assert.Single(Offers(game, card));
    }

    [Theory]
    [InlineData("Snuff Out", 3, 0)]
    [InlineData("Snuff Out", 4, 1)]
    [InlineData("Force of Will", 1, 1)]
    public void TheLifeIsOffered_OnlyWhenThereIsThatMuch(string name, int life, int offers)
    {
        using var game = new TestGame(new TestSeat(Life: life));
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Opt", ZoneType.Hand);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Grizzly Bears");
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));

        // CR 119.4 — life can be paid only up to the life total, all of it included.
        Assert.Equal(offers, Offers(game, card).Length);
    }

    [Theory]
    [InlineData("Daze", "Tropical Island", null)]
    [InlineData("Fireblast", "Taiga", "Mountain")]
    public async Task ANonbasicLandWithTheSubtype_Pays(string name, string land, string? other)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var given = new List<Card> { game.Place(game.Alice, land) };
        if (other is not null) given.Add(game.Place(game.Alice, other));
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();

        Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, card)))));

        Assert.All(given, paid => Assert.NotEqual(ZoneType.Battlefield, paid.Zone));
    }

    [Theory]
    [InlineData("Daze", "Island", ZoneType.Hand)]
    [InlineData("Flare of Denial", "Merfolk of the Pearl Trident", ZoneType.Graveyard)]
    public async Task APermanentYouControlButDoNotOwn_Pays_AndGoesToItsOwner(string name, string permanent, ZoneType to)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var theirs = game.Place(game.Bob, permanent);
        theirs.ChangeController(game.Alice);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();

        Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, card)))));

        Assert.Equal(to, theirs.Zone);
        Assert.Contains(theirs, to == ZoneType.Hand ? game.Bob.Zones.Hand.GetCards() : game.Bob.Zones.Graveyard.GetCards());
    }

    /// <summary>"destroy target nonblack creature" (CR 115.1, 105.2b): a black
    /// creature, one of two colours too, is no target for it.</summary>
    [Fact]
    public void SnuffOut_HasNoTarget_AmongBlackCreatures()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Snuff Out", ZoneType.Hand);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Walking Corpse");
        game.Place(game.Bob, "Rakdos Cackler");

        Assert.Empty(Offers(game, card));

        game.Place(game.Bob, "Memnite");
        Assert.Single(Offers(game, card));
    }

    /// <summary>CR 707.10 — a copy of a spell was not cast: nothing is paid for it.</summary>
    [Fact]
    public async Task ACopyOfASpellPaidThisWay_PaysNothingAgain()
    {
        using var game = new TestGame();
        var force = game.Place(game.Alice, "Force of Will", ZoneType.Hand);
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
        var kept = game.Place(game.Alice, "Opt", ZoneType.Hand);
        var flare = game.Place(game.Alice, "Flare of Duplication", ZoneType.Hand);
        game.Place(game.Alice, "Goblin Piker");
        var theirs = game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        var script = game.Script(game.Alice);
        // The copy keeps its target, the spell the original counters.
        script.OtherTargets = _ => [theirs];

        script.QueueTargets([theirs]);
        var pitch = Offers(game, force).Single(o => ((PrintedAlternativeCost)o.Alternative!).NamedCard == opt);
        Assert.True(await game.ActAsync(game.Alice, Action(pitch)));
        script.QueueTargets([game.Services.Stack.Top!]);
        Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, flare)))));
        await game.ResolveAsync();

        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Exile, opt.Zone);
        Assert.Equal(ZoneType.Hand, kept.Zone);
    }

    /// <summary>"an Island card and another card": the one Island card is not both.</summary>
    [Fact]
    public void Foil_WithOneOtherCardInHand_IsNotOffered()
    {
        using var game = new TestGame();
        var foil = game.Place(game.Alice, "Foil", ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        Assert.Empty(Offers(game, foil));

        game.Place(game.Alice, "Island", ZoneType.Hand);
        Assert.Single(Offers(game, foil));
    }

    /// <summary>One offer for each card that could be exiled, at every priority: none of them weighs the hand to find
    /// what it needs least, so a large hand costs a little more, not twenty times as much.</summary>
    [Fact]
    public void ALargeHandOfCardsToName_IsOfferedWithoutSortingItForEach()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Force of Will", ZoneType.Hand);
        for (var i = 0; i < 40; i++) game.Place(game.Alice, "Opt", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        using var scope = game.Game.EnterScope();
        var context = game.Context();

        AllocationMeasurement.MeasureBytes(() =>
            Assert.Equal(40, OfferedPriorityActions.For(context, game.Services.Effects).OfType<PriorityAction.CastSpell>()
                .Count(cast => cast.AlternativeCost is PrintedAlternativeCost))).AtMost(4_000_000);
    }

    /// <summary>The Forces that keep a factory read the same printed price: one offer for the card of their colour, none
    /// for another card, and none in their own turn.</summary>
    [Theory]
    [InlineData("Force of Negation", "Opt", "Dark Ritual")]
    [InlineData("Force of Despair", "Dark Ritual", "Lightning Bolt")]
    [InlineData("Force of Rage", "Lightning Bolt", "Giant Growth")]
    [InlineData("Force of Vigor", "Giant Growth", "Opt")]
    public void AForceWithAFactory_NamesACardOfItsColor_InAnotherPlayersTurn(string name, string pays, string other)
    {
        using var game = new TestGame();
        var force = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, other, ZoneType.Hand);
        game.Place(game.Bob, "Sol Ring");
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.SetTurn(game.Bob);
        Assert.Empty(Offers(game, force));

        var named = game.Place(game.Alice, pays, ZoneType.Hand);
        Assert.Same(named, ((PrintedAlternativeCost)Assert.Single(Offers(game, force)).Alternative!).NamedCard);

        game.SetTurn(game.Alice);
        Assert.Empty(Offers(game, force));
    }
}
