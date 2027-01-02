using FluentAssertions;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every card whose spell several paragraphs make (<see cref="SpellParagraphs"/>), or one of
/// <see cref="InstructionSpellFamily"/>'s rows reads, plays in a player's game, one that refuses unproved cards, with every
/// printed line doing what it says, in printed order (CR 608.2c). The cards are found in the generated definitions, so a new
/// one is played without a new test, and a line this class cannot play fails.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("the effects of several paragraphs happen in printed order")]
public sealed partial class SpellParagraphsInAGameTests
{
    private const string BlockingCreature = "Target blocking creature you control gets ";
    private const string DrawOne = "Draw a card.";
    private const string DrawX = "Draw X cards.";
    private const string BurnsEachCreature = "Explosive Getaway deals 4 damage to each creature.";
    private const string Convoke = "Convoke";
    private const string ShrinkAll = "All creatures get -3/-3 until end of turn.";
    private const string DestroyCreature = "Destroy target creature.";
    private const string CounterOnTarget = "Put a +1/+1 counter on target creature.";
    private const string DestroyEnchantments = "Destroy all enchantments.";
    private const string Shakes = "Shake the Foundations deals 1 damage to each creature without flying.";

    private const string OpponentDraws = "Target opponent draws a card.";
    private const string GainSeven = "You gain 7 life.";
    private const string ThreeServos = "Create three 1/1 colorless Servo artifact creature tokens.";
    private const string CastUpToThree = "You may cast a spell with mana value 3 or less from your hand without paying its mana cost.";

    private static readonly IReadOnlyDictionary<string, SpellDef> Spells = GeneratedCardInventory.Entries
        .Select(entry => (entry.Name, Spell: entry.Declaration.Faces[0].Spell))
        .Where(card => card.Spell is { } spell
            && (SpellParagraphs.IsComposed(spell) || spell.Effect is EffectDef.InsteadIf { If.AsksOnlyPlayers: true }
                || spell.Effect == new EffectDef.Draw(QuantityDef.AnnouncedX)))
        .ToDictionary(card => card.Name, card => card.Spell!, StringComparer.Ordinal);

    /// <summary>Whether the card's definition makes one spell of several paragraphs, which this class plays whole.</summary>
    internal static bool Composes(string card) => Spells.TryGetValue(card, out var spell) && SpellParagraphs.IsComposed(spell);

    internal static bool DamagesThenCreatesARole(string name) => Composes(name)
        && Lines(name).Select(line => line.Text).ToArray() is [var damage, var role]
        && damage.EndsWith(" damage to target creature.", StringComparison.Ordinal)
        && role.Contains(" Role token attached to ", StringComparison.Ordinal);

    internal static bool DamagesThenMayDiscard(string name) => Composes(name)
        && Lines(name).Select(line => line.Text).ToArray() is [var damage, "You may discard a card. If you do, draw a card."]
        && damage.EndsWith(" damage to target creature.", StringComparison.Ordinal);

    internal static bool DestroysThenShrinks(string name) => Lines(name).Select(line => line.Text).ToArray() is [DestroyCreature, ShrinkAll];

    internal static bool CreatesQuotedLandfallTokenAfterDamage(string name) => Composes(name) && LandfallAfterDamage(name) is not null;

    internal static bool BorrowsThenCastsFromHand(string name) => Composes(name)
        && Lines(name).Select(line => line.Text).ToArray() is
        [
            "Gain control of target creature or Vehicle until end of turn. Untap it. It gains haste until end of turn.",
            "You may cast a spell with mana value 2 or less from your hand without paying its mana cost.",
        ];

    private static (QuotedTokenEvidence Evidence, int Power, int Toughness)? LandfallAfterDamage(string name)
    {
        if (Lines(name).Select(line => line.Text).ToArray() is not [var damage, var creation]
            || !damage.EndsWith(" deals X damage to any target.", StringComparison.Ordinal)
            || QuotedTokenEvidence.Read(SliceInfo.Lower(creation)) is not { } evidence) return null;
        var bonus = Regex.Match(evidence.Quote,
            @"^Whenever a land you control enters, this token gets ([+-][0-9]+)/([+-][0-9]+) until end of turn\.$",
            RegexOptions.CultureInvariant);
        return bonus.Success ? (evidence,
            int.Parse(bonus.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(bonus.Groups[2].Value, CultureInfo.InvariantCulture)) : null;
    }

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Spells.Keys.Order(StringComparer.Ordinal))
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    // Casting restrictions and cost changes have their own games. Only resolving paragraphs have an order here.
    private static IReadOnlyList<PrintedLine> Lines(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        return [.. PrintedLines.Of(card).Where(l => l.Number > 0 && !UncounterableSibling.Is(card, l)
            && !OwnSpellCostInAGameTests.PlaysCost(card, l) && !AlternativeCastPriceInAGameTests.PlaysPrice(card, l))];
    }

    private static CardEntity Row(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    [Fact]
    public void TheCardsOfThisShapeAreFound() => Spells.Should().NotBeEmpty("a game over no card proves nothing");

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedLineHasItsEffect_InPrintedOrder(string name, int seats)
    {
        if (name == KickedSpellGame.Stall)
        {
            await new KickedSpellGame().Play(name, Variant.Plain, seats);
            return;
        }
        if (BorrowsThenCastsFromHand(name))
        {
            await PlayBorrowThenCast(name, seats);
            return;
        }
        if (RoleAndIncubateInstructionInAGameTests.HasComposedRole(name))
        {
            await RoleAndIncubateInstructionInAGameTests.PlaySpell(name, seats);
            return;
        }
        if (DamagesThenMayDiscard(name))
        {
            await DiscardThenDrawSpellInAGameTests.PlaysTheOptionalDiscard(name, seats);
            return;
        }
        var lines = Lines(name).Select(line => line.Text).ToList();
        if (lines is [var timedExile, AdditionalLandPlaySpellInAGameTests.ExtraLand] && TimedTopPlayObserver.Reads(timedExile))
        {
            using var table = TestGame.AtLeastSeats(seats);
            await AdditionalLandPlaySpellInAGameTests.PlayAfterExile(name, Row(name), timedExile);
        }
        else if (lines is [var opening, var follow]
            && OrderedStepsSpellInAGameTests.ReadPermanentRiderSpell(opening + " " + follow)
                is { Scry: not null } permanent)
            await OrderedStepsSpellInAGameTests.PlayPermanentRider(name, permanent.Rider, seats, permanent.Scry);
        else if (lines is [var firstLine, DrawOne])
        {
            await ActsThenDraws(name, Game(seats, name), Variant.Plain);
            var targets = Spells[name].Targets;
            if (targets.Count == 1)
            {
                await DrawAfterChangingTargets(name, seats, choose: true, expectDraw: false);
                if (targets[0].Min == 0)
                    await DrawAfterChangingTargets(name, seats, choose: false, expectDraw: true);
            }
            else if (targets.Count == 0 && firstLine.Contains("creatures", StringComparison.OrdinalIgnoreCase))
                await DrawAfterChangingTargets(name, seats, choose: false, expectDraw: true);
        }
        else if (lines is [_, var take] && TopTakeObserver.Reads(take))
            await SpellRowGame.For(TopTakeSpellGame.Key).PlayCard(name, Variant.Plain, seats);
        else if (ExileTopForPlaySpellGame.PumpsBeforeExiling(name))
            await ExileTopForPlaySpellGame.Plays(name, Variant.Plain, seats);
        else if (lines is [var shield, var scry] && PutCountersSpellInAGameTests.ShieldsBeforeScry(shield, scry))
            await PutCountersSpellInAGameTests.PutShieldBeforeScry(name, seats);
        else if (lines is [var beforeLook, var lookWords] && ReadLibraryLook(lookWords) is { } look)
            await LooksAfterAnotherInstruction(name, seats, beforeLook, look);
        else if (lines is ["Assist", "Support X.", "Each creature with a +1/+1 counter on it gains trample until end of turn."])
        {
            await CounterActionGames.PlaySupportThenTrample(name, seats, 0);
            await CounterActionGames.PlaySupportThenTrample(name, seats, 2);
        }
        else if (lines is [DrawX]) await DrawsX(name, seats, convoke: false);
        else if (lines is [Convoke, DrawX]) await DrawsX(name, seats, convoke: true);
        else if (lines is ["Improvise", DrawX]) await DrawsX(name, seats, convoke: false, improvise: true);
        else if (lines is [CounterOnTarget, CounterOnTarget]) await PutsACounterForEach(name, seats, gone: 0, same: false);
        else if (lines is [OpponentDraws, GainSeven]) await AnOpponentDrawsThenYouGain(name, seats);
        else if (lines is [ThreeServos, CastUpToThree]) await CreatesThenCastsFromHand(name, seats);
        else if (lines is [ShrinkAll, CastUpToThree]) await ShrinksThenCastsFromHand(name, seats);
        else if (lines is [DestroyCreature, ShrinkAll])
        {
            await DestroysThenShrinks(name, seats, leaves: false);
            await DestroysThenShrinks(name, seats, leaves: true);
        }
        else if (lines is [var first, var second] && first.StartsWith("Return up to ", StringComparison.Ordinal)
            && second.StartsWith("You may cast a spell with mana value ", StringComparison.Ordinal))
        {
            await ReturnsThenCastsFromHand(name, seats, choose: true, remove: false);
            await ReturnsThenCastsFromHand(name, seats, choose: false, remove: false);
            await ReturnsThenCastsFromHand(name, seats, choose: true, remove: true);
        }
        else if (lines is [var exile, BurnsEachCreature] && ReturnsWhatItExiles(exile)) await ExilesThenBurns(name, seats);
        else if (lines is [var explores, "You may play an additional land this turn."]
            && FixedKeywordWords.Read(explores.TrimEnd('.')) is { Game: ExploreKeywordGame })
        {
            using var table = TestGame.AtLeastSeats(seats);
            await AdditionalLandPlaySpellInAGameTests.PlayPermission(name);
        }
        else if (lines is [var makesTokens, "Investigate."] && CreatesCreatureTokens(name, makesTokens))
            await CreatesThenInvestigates(name, seats, makesTokens);
        else if (lines is [var pumps, "Investigate." or "Create a Clue token."] && Pumps(pumps))
        {
            await PumpsThenMakesAClue(name, seats, pumps, leaves: false);
            await PumpsThenMakesAClue(name, seats, pumps, leaves: true);
        }
        else if (lines is [var firstAction, "Investigate."] && ActsThenInvestigates(firstAction))
        {
            await ActsThenInvestigates(name, seats, firstAction);
            await ActsThenInvestigates(name, seats, firstAction, loses: 1);
            if (firstAction.StartsWith("Tap up to ", StringComparison.Ordinal))
            {
                await ActsThenInvestigates(name, seats, firstAction, choose: false);
                await ActsThenInvestigates(name, seats, firstAction, loses: 2);
            }
        }
        else if (lines is [var exileTop, var makes] && exileTop.StartsWith("Exile the top three cards", StringComparison.Ordinal)
            && PredefinedTokenWords.Read(makes.TrimEnd('.')) is { } predefined)
            await ExilesBeforeCreatingTokens(name, seats, predefined);
        else if (lines is [var reveal, var rider] && RevealThenRider(reveal, rider))
            await RevealsBeforeTheRider(name, seats, reveal, rider);
        else if (lines is [var returnLine, var amass]
            && FixedKeywordWords.Read(amass.TrimEnd('.')) is { Game: AmassKeywordGame } action)
            await ReturnsThenAmasses(name, seats, returnLine, action.Count);
        else if (Spells[name].Effect is EffectDef.Instructions
                     { Steps: [EffectDef.PlayerSacrifices { Who: Drawers.Target }, EffectDef.CreateCreatureTokens] }
                 && lines is [_, var creation]
                 && QuotedTokenEvidence.Read(SliceInfo.Lower(creation)) is { } token
                 && token.Quote == "Whenever you cast a noncreature spell, this token deals 1 damage to each opponent.")
            await SacrificeThenWizard(name, seats, token);
        else if (JoinedBoardLine.ReadActionSpell(string.Join(" ", lines), name) is { } actions)
            await OrderedStepsSpellInAGameTests.PlayJoinedBoard(name, actions, seats);
        else if (LandfallAfterDamage(name) is { } landfall)
        {
            await DamageThenLandfallToken(name, seats, landfall, leaves: false);
            await DamageThenLandfallToken(name, seats, landfall, leaves: true);
        }
        else if (ResolvesWithGraveyardCount(name, seats, lines) is { } graveyardGame) await graveyardGame;
        else if (PumpBeforeEquippedGrant(Row(name)) is not null)
            await SpellRowGame.For("turn-change").PlayCard(name, Variant.Plain, seats);
        else if (Spells[name].Effect is EffectDef.InsteadIf
            or EffectDef.Instructions { Steps: [EffectDef.Destroy, EffectDef.Conditional { Then: EffectDef.GainLife }] }
            or EffectDef.Instructions { Steps: [EffectDef.Sequence, EffectDef.Conditional { Then: EffectDef.GrantKeywords }] })
            await SpellRowGame.For(ConditionedSpellRow.Name).PlayCard(name, Variant.Plain, seats: seats);
        else if (lines is [var counter, "Suspect up to one target creature."]
            && counter.StartsWith("Counter target spell", StringComparison.Ordinal))
            await SpellRowGame.For("keyword-action").PlayCard(name, Variant.Plain, seats);
        else if (lines.Count > 1 && lines.All(words => BoardSpellGame.Of(Row(name), words) is not null))
        {
            // Every paragraph has a board, so the row game arranges their targets and checks them on one cast.
            var family = InstructionSpellInAGameTests.Family;
            var firstReading = family.LinesOf(name)[0].Reading;
            await SpellRowGame.For(InstructionSpellFamily.PartitionOf(firstReading)).PlayCard(name, Variant.Plain, seats);
        }
        else throw new InvalidOperationException($"{name} prints lines with no game here: {string.Join(" / ", lines)}");
    }

    private static async Task SacrificeThenWizard(string name, int seats, QuotedTokenEvidence evidence)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Bob;
        var victims = game.Players.ToDictionary(player => player, player => game.Place(player, "Grizzly Bears"));
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, FaceCast.PoolMana(Row(name).ManaCost!));
        var moves = game.Record<CardMovedEvent>();
        var losses = game.Players.ToDictionary(player => player, player => player.LifeTotal);

        Assert.True(await game.CastAsync(you, spell, foe));
        await game.ResolveAsync();

        var death = moves.FindIndex(move => move.Card == victims[foe] && move.ToZone == ZoneType.Graveyard);
        var birth = moves.FindIndex(move => move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } });
        Assert.True(death >= 0 && death < birth, "CR 608.2c: the chosen creature is sacrificed before the token enters");
        evidence.Check(you, [(Permanent)moves[birth].Card], evidence.Token.Count);
        Assert.All(victims.Where(pair => pair.Key != foe), pair => Assert.Equal(ZoneType.Battlefield, pair.Value.Zone));
        Assert.All(losses, pair => Assert.Equal(pair.Value, pair.Key.LifeTotal));

        await ScenarioKit.Cast(game, you, "Opt", "U");
        await game.ResolveAsync();
        Assert.All(losses, pair => Assert.Equal(pair.Value - (pair.Key == you ? 0 : 1), pair.Key.LifeTotal));
    }

    private static async Task DamageThenLandfallToken(string name, int seats,
        (QuotedTokenEvidence Evidence, int Power, int Toughness) landfall, bool leaves)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var victim = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var other = (Permanent)game.Place(you, "Grizzly Bears");
        var spell = game.Place(you, name, ZoneType.Hand);
        const int amount = 3;
        game.Script(you).QueueX(amount);
        game.AddMana(you, FaceCast.PoolMana(Row(name).ManaCost!.Replace("{X}", "{3}", StringComparison.Ordinal)));
        var hits = game.Record<DamageDealtEvent>();
        var arrivals = game.Record<CardMovedEvent>();
        var damageWhenMade = new List<int>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } })
                damageWhenMade.Add(victim.MarkedDamage);
        });

        Assert.True(await game.CastAsync(you, spell, victim));
        Assert.True(you.ManaPool.IsEmpty);
        Assert.Empty(hits);
        if (leaves) game.Leave(victim, ZoneType.Hand);
        await game.ResolveAsync();

        var tokens = arrivals.Where(move => move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } })
            .Select(move => (Permanent)move.Card).ToArray();
        Assert.Equal(0, other.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        if (leaves)
        {
            // CR 608.2b: the sole target is illegal, so neither paragraph does anything.
            Assert.Empty(hits);
            Assert.Empty(tokens);
            return;
        }

        var hit = Assert.Single(hits);
        Assert.Equal((spell, victim, amount), (hit.SourceCard, hit.TargetCard, hit.Amount));
        Assert.All(damageWhenMade, damage => Assert.Equal(amount, damage));
        landfall.Evidence.Check(you, tokens, landfall.Evidence.Token.Count);
        foreach (var player in new[] { game.Bob, you })
        {
            game.SetTurn(player);
            var land = game.Place(player, "Forest", ZoneType.Hand);
            Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)));
            await game.ResolveAsync();
            var triggered = player == you ? 1 : 0;
            Assert.All(tokens, token =>
            {
                Assert.Equal(landfall.Evidence.Token.Power + triggered * landfall.Power, token.GetEffectivePower());
                Assert.Equal(landfall.Evidence.Token.Toughness + triggered * landfall.Toughness, token.GetEffectiveToughness());
            });
        }
        await game.BeginStepAsync(StepStateType.Cleanup);
        landfall.Evidence.Check(you, tokens, landfall.Evidence.Token.Count);
    }

    // CR 608.2b–c: no legal chosen targets means the spell does not resolve.
    // A cast that chose zero targets, or a group spell on an empty board, still draws.
    private static async Task DrawAfterChangingTargets(string name, int seats, bool choose, bool expectDraw)
    {
        using var game = Game(seats, name);
        var caster = game.Alice;
        var row = Row(name);
        var card = InHand(game, name);
        IReadOnlyList<object> leaving = [];
        if (Spells[name].Targets.Count > 0)
        {
            var board = await Arrange(game, row, Lines(name)[0].Text, caster);
            if (choose)
            {
                if (board.Targets.Count == 0 || board.Targets.Any(target => target is not
                    (Permanent { IsPresentOnBattlefield: true }) && (target is not Player player || player == caster))) return;
                leaving = board.Targets;
            }
            game.Script(caster).QueueTargets(choose ? board.Targets : []);
        }

        FundDraw(game, caster, row);
        (await game.CastAsync(caster, card)).Should().BeTrue();
        foreach (var target in leaving)
        {
            if (target is Player player)
            {
                // CR 702.11c: an opponent with hexproof is an illegal player target, even at two seats.
                game.Place(player, "Leyline of Sanctity");
            }
            else if (Lines(name)[0].Text.StartsWith(BlockingCreature, StringComparison.Ordinal))
                ((Permanent)target).RemoveFromCombat();
            else game.Leave((Permanent)target, ZoneType.Exile);
        }
        var drawn = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        drawn.Select(draw => draw.Player).Should().Equal(expectDraw ? [caster] : []);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2b–c: the other creatures still have their original size when the
    // target is destroyed. If it is gone, even the untargeted shrink is skipped.
    private static async Task DestroysThenShrinks(string name, int seats, bool leaves)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var foe = game.Players[^1];
        var card = InHand(game, name);
        var chosen = (Permanent)game.Place(foe, "Rumbling Baloth");
        var yourOther = (Permanent)game.Place(you, "Rumbling Baloth");
        var theirOther = (Permanent)game.Place(foe, "Rumbling Baloth");
        var atDestruction = new List<(int Mine, int Theirs)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == chosen && move.ToZone == ZoneType.Graveyard)
                atDestruction.Add((yourOther.GetEffectiveToughness(), theirOther.GetEffectiveToughness()));
        });
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        (await game.CastAsync(you, card, chosen)).Should().BeTrue();
        if (leaves) game.Leave(chosen, ZoneType.Exile);
        await game.ResolveAsync();

        chosen.Zone.Should().Be(leaves ? ZoneType.Exile : ZoneType.Graveyard);
        atDestruction.Should().Equal(leaves ? [] : [(4, 4)]);
        foreach (var creature in new[] { yourOther, theirOther })
            (creature.GetEffectivePower(), creature.GetEffectiveToughness()).Should().Be(leaves ? (4, 4) : (1, 1));
    }

    // CR 115.6, 608.2b-c, 608.2g. Choosing no targets still lets the caster play a spell.
    // If every chosen target is illegal, even the untargeted instruction is skipped.
    private static async Task ReturnsThenCastsFromHand(string name, int seats, bool choose, bool remove)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var foe = game.Players[^1];
        var spell = InHand(game, name);
        var recast = choose && !remove;
        var creature = game.Place(you, "Hill Giant", recast ? ZoneType.Battlefield : ZoneType.Hand);
        var artifact = game.Place(foe, "Darksteel Relic");
        var other = game.Place(foe, "Memnite");
        var above = game.Place(you, "Spined Wurm", ZoneType.Hand);
        game.Script(you).QueueTargets(!choose ? [] : remove ? [artifact, other] : [creature, artifact, other]);
        var asked = 0;
        game.Script(you).QueueFromHand(candidates =>
        {
            asked++;
            candidates.Should().Equal(creature);
            creature.Zone.Should().Be(ZoneType.Hand);
            if (choose) artifact.Zone.Should().Be(ZoneType.Hand);
            return creature;
        });
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        (await game.CastAsync(you, spell)).Should().BeTrue();
        if (remove)
        {
            game.Leave((Permanent)artifact, ZoneType.Exile);
            game.Leave((Permanent)other, ZoneType.Exile);
        }
        await game.ResolveAsync();

        asked.Should().Be(remove ? 0 : 1);
        creature.Zone.Should().Be(remove ? ZoneType.Hand : ZoneType.Battlefield);
        var destination = !choose ? ZoneType.Battlefield : remove ? ZoneType.Exile : ZoneType.Hand;
        artifact.Zone.Should().Be(destination);
        other.Zone.Should().Be(destination);
        above.Zone.Should().Be(ZoneType.Hand);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 608.2c, 608.2g: the tokens are made, then the caster is asked, and what they cast waits on the stack until the
    // spell has finished.
    internal static async Task PlayBorrowThenCast(string name, int seats)
    {
        foreach (var leaves in new[] { false, true })
        {
            using var game = Game(seats, name);
            var you = game.Alice;
            var foe = game.Players[^1];
            var target = (Permanent)game.Place(foe, "Smuggler's Copter");
            var eligible = game.Place(you, "Grizzly Bears", ZoneType.Hand);
            var tooExpensive = game.Place(you, "Hill Giant", ZoneType.Hand);
            var land = game.Place(you, "Forest", ZoneType.Hand);
            var spell = InHand(game, name);
            target.Tap();
            var asked = false;
            game.Script(you).QueueFromHand(candidates =>
            {
                asked = true;
                Assert.Equal(eligible, Assert.Single(candidates));
                Assert.Same(you, target.Controller);
                Assert.False(target.IsTapped);
                Assert.True(target.HasEffectiveKeyword("Haste"));
                return eligible;
            });

            game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
            Assert.True(await game.CastAsync(you, spell, [target]));
            if (leaves) game.Leave(target, ZoneType.Exile);
            await game.ResolveAsync();

            Assert.Equal(!leaves, asked);
            Assert.Equal(leaves ? ZoneType.Hand : ZoneType.Battlefield, eligible.Zone);
            Assert.Equal(ZoneType.Hand, tooExpensive.Zone);
            Assert.Equal(ZoneType.Hand, land.Zone);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            if (leaves) continue;
            game.Services.Effects.ExpireEndOfTurn();
            Assert.Same(foe, target.Controller);
        }
    }

    private static async Task CreatesThenCastsFromHand(string name, int seats)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var spell = InHand(game, name);
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var giant = game.Place(you, "Hill Giant", ZoneType.Hand);
        game.Place(you, "Forest", ZoneType.Hand);
        foreach (var other in game.Players.Skip(1)) game.Place(other, "Grizzly Bears", ZoneType.Hand);
        var tokensAtTheQuestion = -1;
        game.Script(you).QueueFromHand(candidates =>
        {
            tokensAtTheQuestion = Servos(you).Count;
            candidates.Should().Equal(bears);
            return bears;
        });
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));

        (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        await game.ResolveAsync();

        tokensAtTheQuestion.Should().Be(3, "the lines are followed in printed order");
        Servos(you).Should().HaveCount(3).And.OnlyContain(token => token.Power == 1 && token.Toughness == 1
            && token.HasType(CardType.Artifact) && token.HasType(CardType.Creature) && string.IsNullOrEmpty(token.ManaCost));
        bears.Zone.Should().Be(ZoneType.Battlefield);
        giant.Zone.Should().Be(ZoneType.Hand);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Players.Skip(1).Should().OnlyContain(other => other.Zones.Hand.GetCards().Count() == 1 && Servos(other).Count == 0);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 608.2c, 704.3, 611.2c: every creature shrinks, the caster casts before any dies, and what they cast is not shrunk.
    private static async Task ShrinksThenCastsFromHand(string name, int seats)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var spell = InHand(game, name);
        var courser = (Card)game.Place(you, "Centaur Courser", ZoneType.Hand);
        var theirs = game.Players.Select(player => (Creature)game.Place(player, "Grizzly Bears")).ToList();
        var wurm = (Creature)game.Place(game.Bob, "Craw Wurm");
        var toughnessAtTheQuestion = int.MinValue;
        game.Script(you).QueueFromHand(candidates =>
        {
            toughnessAtTheQuestion = wurm.GetEffectiveToughness();
            candidates.Should().Equal(courser);
            return courser;
        });
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));

        (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        await game.ResolveAsync();

        toughnessAtTheQuestion.Should().Be(1, "the lines are followed in printed order");
        theirs.Should().OnlyContain(bears => bears.Zone == ZoneType.Graveyard);
        wurm.GetEffectivePower().Should().Be(3);
        courser.Zone.Should().Be(ZoneType.Battlefield);
        ((Creature)courser).GetEffectiveToughness().Should().Be(3);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    private static List<Creature> Servos(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Creature>().Where(card => card.HasSubtype(CardSubtype.Servo))];

    // CR 608.2c: the chosen opponent draws, then the caster gains the life, read as the card is drawn.
    private static async Task AnOpponentDrawsThenYouGain(string name, int seats)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var foe = game.Players[^1];
        var life = you.LifeTotal;
        var drawn = game.Record<CardDrawnEvent>();
        var lifeAtTheDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => lifeAtTheDraw.Add(you.LifeTotal));
        game.Place(foe, "Forest", ZoneType.Library);
        var spell = InHand(game, name);
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));

        (await game.CastAsync(you, spell, foe)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        await game.ResolveAsync();

        drawn.Select(d => d.Player).Should().Equal(foe);
        lifeAtTheDraw.Should().Equal(life);
        you.LifeTotal.Should().Be(life + 7);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static TestGame Game(int seats, string name)
    {
        var deck = new[] { name, "Forest", "Forest", "Forest", "Forest", "Forest" };
        Table.Count();
        return new(alice: new(Deck: deck), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null, playersGame: true);
    }

    private static Card InHand(TestGame game, string name)
    {
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);
        return card;
    }

    /// <summary>Whether this class plays the card whole.</summary>
    internal static bool PlaysWhole(string card) => Spells.ContainsKey(card);

    internal static bool FirstInstructionThenDraws(string name) =>
        Composes(name) && Lines(name).Select(line => line.Text).ToArray() is [_, DrawOne];

    /// <summary>The cards whose spell several paragraphs make.</summary>
    internal static IEnumerable<string> Composed => Spells.Keys.Where(Composes).Order(StringComparer.Ordinal);

    /// <summary>The composed card's game in the seating a scenario of another family asks for, so the families whose lines it
    /// prints play it whole in their own sweeps.</summary>
    internal static Task Plays(string name, Variant variant)
    {
        if (name == KickedSpellGame.Stall) return new KickedSpellGame().PlayCard(name, variant);
        // CR 707.10, 115.1: a third seat can be a legal opponent of both the caster and the copy's controller.
        var first = Lines(name)[0].Text;
        var seats = variant == Variant.Copy
            && (first.StartsWith("Target opponent", StringComparison.Ordinal) || PermanentBanGame.IsDetain(first)) ? 3 : 2;
        return ActsThenDraws(name, Table.New(variant, ScenarioKit.Library, atLeast: seats), variant);
    }

    private static void FundDraw(TestGame game, Player caster, CardEntity row)
    {
        var cost = row.ManaCost ?? "";
        if (cost.Contains("{X}", StringComparison.Ordinal))
        {
            game.Script(caster).QueueX(BoardSpellGame.X);
            cost = cost.Replace("{X}", $"{{{BoardSpellGame.X}}}", StringComparison.Ordinal);
        }
        game.AddMana(caster, SpellLines.Mana(cost));
    }

    // CR 608.2c: the instruction, then the draw. The state the instruction leaves is read as the card is drawn.
    private static async Task ActsThenDraws(string name, TestGame opened, Variant variant)
    {
        using var game = opened;
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var copy = variant == Variant.Copy;
        var caster = copy ? owner : you;
        var row = Row(name);
        game.SetTurn(caster);
        var done = await Arrange(game, row, Lines(name)[0].Text, caster, copy ? [owner, you] : [caster]);
        var drawn = game.Record<CardDrawnEvent>();
        var doneAtTheDraw = new List<bool>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw => doneAtTheDraw.Add(done.AtDraw?.Invoke(draw.Player) ?? done.Check()));

        var spell = game.Place(owner, name, ReferenceEquals(owner, caster) ? ZoneType.Hand : ZoneType.Exile);
        FundDraw(game, caster, row);
        game.Script(caster).QueueTargets(done.Targets);
        if (ReferenceEquals(owner, caster))
            (await game.CastAsync(caster, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        else
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            ExilePlayPermission.Grant(spell, caster, PermittedCastPrice.ItsManaCost);
            var way = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should()
                .BeTrue($"{name} is cast from exile ({CardImplementation.RefusalOf(spell)?.Reason})");
        }
        if (done.Offered is { } offered)
            game.Script(caster).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should()
                .BeEquivalentTo(offered, "exactly what the words name may be chosen (CR 115.1)");
        drawn.Should().BeEmpty("nothing is done until the spell resolves");

        if (copy)
        {
            var original = game.Services.Stack.Top!;
            var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(you, "RR");
            game.Script(you).QueueTargets([original]);
            // The copier keeps what the copy has: it is asked once for each target ("choose none to keep").
            foreach (var target in done.Targets) game.Script(you).QueueTargets(done.TargetsAreTheCasters ? [] : [target]);
            (await game.CastAsync(you, copier)).Should().BeTrue("the spell is copied");
        }
        await game.ResolveAsync();
        await done.Then();

        // CR 707.10, 608.2b: the copy keeps the targets and resolves first. With no target both spells act. A permanent it
        // removes is no legal target of the original; a card in the caster's graveyard is none of the copier's.
        Player[] drew = !copy ? [you] : done.Targets.Count == 0 || done.TargetsStay ? [you, owner] : done.TargetsAreTheCasters ? [owner] : [you];
        done.Check().Should().BeTrue($"{Lines(name)[0].Text} is done");
        done.Finished?.Invoke(drew.Length);
        drawn.Select(d => d.Player).Should().Equal(drew);
        doneAtTheDraw.Should().OnlyContain(at => at || done.TargetsAreTheCasters || done.SeenOnlyAfterwards, "the lines are followed in printed order");
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    /// <summary>CR 701.6a, 400.7: countered, the spell does none of its lines; the same card cast again does them all once.</summary>
    internal static async Task CounteredThenCastAgain(string name)
    {
        if (name == KickedSpellGame.Stall)
        {
            await new KickedSpellGame().CounteredThenCastAgain(name);
            return;
        }
        var row = Row(name);
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var done = await Arrange(game, row, Lines(name)[0].Text, you);
        var drawn = game.Record<CardDrawnEvent>();
        var spell = game.Place(you, name, ZoneType.Hand);
        FundDraw(game, you, row);
        game.Script(you).QueueTargets(done.Targets);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();

        // CR 101.2: a spell that can't be countered resolves through the counterspell, so there is no new object to cast.
        if (PrintedLines.Of(row).Any(line => line.Number > 0 && UncounterableSibling.Is(row, line)))
        {
            await done.Then();
            done.Check().Should().BeTrue($"{name} can't be countered");
            drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(you);
            return;
        }

        drawn.Should().BeEmpty();
        done.Check().Should().BeFalse("a countered spell does none of its instructions");
        spell.Zone.Should().Be(ZoneType.Graveyard);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        // The first cast's stack targets have since resolved. Arrange new entries for this cast (CR 601.2c).
        if (done.Targets.Any(target => target is Majik.Core.Stack.IStackObject))
            done = await Arrange(game, row, Lines(name)[0].Text, you);
        FundDraw(game, you, row);
        game.Script(you).QueueTargets(done.Targets);
        (await game.CastAsync(you, spell)).Should().BeTrue("the new object is cast as a new spell");
        await game.ResolveAsync();
        await done.Then();

        done.Check().Should().BeTrue();
        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(you);
    }

    /// <summary>CR 121.4, 704.5b: with no card to draw the instruction is still done, and the caster loses.</summary>
    internal static async Task WithNoCardToDraw(string name)
    {
        var row = Row(name);
        using var game = new TestGame();
        var you = game.Alice;
        var done = await Arrange(game, row, Lines(name)[0].Text, you);
        var spell = game.Place(you, name, ZoneType.Hand);
        FundDraw(game, you, row);
        game.Script(you).QueueTargets(done.Targets);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        // Read as the spell is put into the graveyard: at three seats or more its caster then leaves with their objects (CR 800.4a).
        var doneAsItResolved = false;
        game.Services.EventBus.Subscribe<CardMovedEvent>(moved =>
        {
            if (ReferenceEquals(moved.Card, spell) && moved.ToZone == ZoneType.Graveyard) doneAsItResolved = done.Check();
        });
        await game.ResolveAsync();

        // A return to the top supplies the draw even with a library that started empty.
        // Nothing more is played by a player with no card left: a shield is seen as it is.
        doneAsItResolved.Should().BeTrue($"{Lines(name)[0].Text} is done");
        game.CheckStateBasedActions();
        you.HasLost.Should().Be(!done.SuppliesDraw);
        game.Bob.HasLost.Should().BeFalse();
    }

    private sealed record Arranged(
        List<object> Targets, IReadOnlyList<object>? Offered, Func<bool> Check, Action<int>? Finished = null,
        bool TargetsAreTheCasters = false, bool TargetsStay = false)
    {
        /// <summary>What is played once the spell has resolved, so that what it did can be seen.</summary>
        public Func<Task> Then { get; init; } = () => Task.CompletedTask;
        public Func<Player, bool>? AtDraw { get; init; }

        // A copy's draw comes before the original's instruction.
        public bool SeenOnlyAfterwards { get; init; }
        public bool SuppliesDraw { get; init; }
    }

    private static async Task<Arranged> Arrange(
        TestGame game, CardEntity row, string instruction, Player you, IReadOnlyList<Player>? casters = null)
    {
        if (row.Name == KickedSpellGame.Stall)
        {
            var foe = game.Players.First(player => player != you);
            var victim = (Permanent)game.Place(foe, "Hill Giant");
            return new([victim], null, () => victim.IsTapped && victim.Counters.Count(Majik.Core.Counters.CounterType.Stun) == 0);
        }
        if (PermanentRiderObservation.Read(instruction) is { Tapped: true, Counter: { } counter, Counters: > 0 } bound)
        {
            var foe = game.Players.First(player => player != you);
            var victim = (Permanent)game.Place(foe, "Hill Giant");
            return new([victim], null, () => victim.IsTapped && victim.Counters.Count(counter) >= bound.Counters,
                times => Assert.Equal(times * bound.Counters, victim.Counters.Count(counter)), TargetsStay: true);
        }
        if (ArrangeLibraryAction(game, instruction, you) is { } library) return library;
        if (FixedKeywordWords.Read(instruction.TrimEnd('.')) is { Game: IncubateKeywordGame kind } incubate)
        {
            var players = casters ?? [you];
            var actions = game.Record<KeywordActionEvent>();
            IEnumerable<Permanent> Incubators(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(token => token.IsToken && token.Name == "Incubator Token");
            var before = game.Players.SelectMany(Incubators).ToHashSet();
            bool Incubated(Player player) => Incubators(player).Any(token => !before.Contains(token) && Counters(token) == incubate.Count);
            return new([], null, () => players.Any(Incubated), times =>
                {
                    var completed = actions.Where(action => action.Action == kind.Id).ToArray();
                    completed.Select(action => action.Player).Should().BeEquivalentTo(players);
                    Assert.All(completed, action => Assert.Equal(incubate.Count, action.Amount));
                    Assert.All(players, player => Assert.True(Incubated(player)));
                    Assert.Equal(times, game.Players.SelectMany(Incubators).Count(token => !before.Contains(token)));
                }) { AtDraw = Incubated };
        }
        var gameForLine = BoardSpellGame.Of(row, instruction);
        if (gameForLine is null && ColorChangeWitness.Read(instruction) is not null)
            gameForLine = BoardSpellGame.OfRow("change-colors", SliceInfo.Lower(instruction.TrimEnd('.')));
        if (gameForLine is { } arrange)
        {
            var players = casters ?? [you];
            var foe = instruction.StartsWith("Target opponent", StringComparison.Ordinal)
                ? game.Players.First(player => !players.Contains(player))
                : game.Players.First(player => player != you);
            var board = arrange(game, players, foe);
            // CR 509.1, 608.2b: the opponent who copies a spell naming your blocker cannot keep that target legal.
            var targetsOwnBlocker = instruction.StartsWith(BlockingCreature, StringComparison.Ordinal);
            var shielded = board.Chosen is [Permanent chosen] && instruction.StartsWith("Regenerate", StringComparison.Ordinal)
                ? chosen : null;
            var played = false;
            // CR 608.2b: these words name the caster's own, which the controller of a copy does not control.
            var onlyTheCasters = targetsOwnBlocker || instruction.Contains(" you control", StringComparison.Ordinal)
                && (ReturnsWhatItExiles(instruction) || instruction.Contains(" gains protection from ", StringComparison.Ordinal));
            // A board of one slot lists its targets there (a prevention's creature).
            var slot = board.Slots is [var only] ? only : null;
            Func<bool>? atDraw = board.AtDraw;
            return new([.. slot?.Chosen ?? board.Chosen], slot?.Named ?? board.Named,
                () => board.CheckAtResolution?.Invoke()
                    // Until the board is played, a shield with no number is judged by what would be dealt now.
                    ?? (!played && atDraw is not null ? atDraw()
                        : !played && shielded is { HasRegenerationShield: true } || board.Observe() == board.ExpectedResult()),
                // A permanent exiled and returned is a new object to the spell that resolves second (CR 400.7); a
                // copier's controller has no creature its words name.
                TargetsAreTheCasters: onlyTheCasters,
                // A countered entry has left the stack: the other of a copy and its original has no legal target.
                TargetsStay: !onlyTheCasters && !instruction.StartsWith("Return", StringComparison.Ordinal)
                    && !ReturnsWhatItExiles(instruction)
                    && !(instruction.StartsWith("Exile ", StringComparison.Ordinal)
                        && board.Chosen.Any(target => target is Card { Zone: ZoneType.Graveyard }))
                    && !instruction.StartsWith("Counter", StringComparison.Ordinal))
            {
                Then = async () =>
                {
                    played = true;
                    await board.Then();
                },
                AtDraw = atDraw is null ? null : _ => atDraw(),
                // CR 615.1: a prevention is seen as it resolves, before the draw, also beside a copy.
                SeenOnlyAfterwards = casters is { Count: > 1 } && atDraw is null,
            };
        }

        // A pump of one paragraph has the turn-change row's board.
        if (Pumps(instruction))
        {
            var board = BoardSpellGame.OfRow("turn-change", SliceInfo.Lower(instruction.TrimEnd('.')))
                (game, casters ?? [you], game.Players.First(p => !ReferenceEquals(p, you)));
            return new([.. board.Chosen], board.Named, () => board.Observe() == board.Expected, TargetsStay: true)
            {
                Then = board.Then,
                SeenOnlyAfterwards = casters is { Count: > 1 },
            };
        }

        if (instruction == DestroyEnchantments)
        {
            var enchantments = game.Players.Select(p => (Permanent)game.Place(p, "Glorious Anthem")).ToList();
            var bears = game.Place(game.Players[^1], "Grizzly Bears");
            return new([], null, () => enchantments.All(e => e.Zone == ZoneType.Graveyard),
                _ => bears.Zone.Should().Be(ZoneType.Battlefield, "only enchantments are destroyed"));
        }

        if (instruction == Shakes)
        {
            var ground = game.Players.Select(p => (Permanent)game.Place(p, "Hill Giant")).ToList();
            var fliers = game.Players.Select(p => (Permanent)game.Place(p, "Serra Angel")).ToList();
            var life = game.Players.Select(p => p.LifeTotal).ToList();
            return new([], null, () => ground.All(c => c.MarkedDamage > 0), spells =>
            {
                ground.Should().OnlyContain(c => c.MarkedDamage == spells);
                fliers.Should().OnlyContain(c => c.MarkedDamage == 0);
                game.Players.Select(p => p.LifeTotal).Should().Equal(life);
            });
        }

        if (CounterTargets(instruction) is { } maximum)
        {
            var creatures = game.Players.Select(p => (Permanent)game.Place(p, "Hill Giant")).ToList();
            foreach (var player in game.Players) game.Place(player, "Mind Stone");
            var chosen = creatures.TakeLast(maximum).ToArray();
            return new([.. chosen], [.. creatures], () => chosen.All(creature => Counters(creature) > 0), spells =>
                creatures.Select(Counters).Should().Equal(creatures.Select(c => chosen.Contains(c) ? spells : 0)), TargetsStay: true);
        }

        if (new DamageToAnyTargetFamily().Read(row, instruction) is { } damage)
        {
            var amount = int.Parse(damage.Parameters, System.Globalization.CultureInfo.InvariantCulture);
            var walls = game.Players.Select(p => (Permanent)game.Place(p, "Wall of Stone")).ToList();
            foreach (var player in game.Players) game.Place(player, "Mind Stone");
            return new([walls[^1]], [.. game.Players, .. walls], () => walls[^1].MarkedDamage > 0, spells =>
            {
                walls.Select(w => w.MarkedDamage).Should().Equal(walls.Select(w => w == walls[^1] ? spells * amount : 0));
                game.Players.Should().OnlyContain(p => p.LifeTotal == 20);
            }, TargetsStay: true);
        }

        if (new GraveyardReturnSpellFamily().Read(row, instruction) is { } returned)
        {
            GraveyardReturnSpellGame.Stock(game);
            var (_, words) = GraveyardReturnSpellGame.Parts(returned);
            var named = GraveyardReturnSpellGame.Named(you, words);
            var picked = GraveyardReturnSpellGame.Pick(named, words);
            var others = GraveyardReturnSpellGame.Others(game, picked);
            if (GraveyardReturnSpellFamily.PartitionOf(returned) == GraveyardReturnSpellFamily.ToLibrary)
            {
                // CR 401.4, 608.2c: choose the last target as the next draw. The others stay on top in that order.
                var ordered = picked.AsEnumerable().Reverse().ToList();
                game.Script(you).QueueChoice(_ => [.. ordered]);
                return new([.. picked], [.. named], () => ordered[0].Zone == ZoneType.Hand
                    && you.Zones.Library.GetCards().Take(ordered.Count - 1).SequenceEqual(ordered.Skip(1)),
                    _ => others.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard), TargetsAreTheCasters: true)
                    { SuppliesDraw = true };
            }
            return new([.. picked], [.. named], () => picked.All(c => c.Zone == ZoneType.Hand),
                _ => GraveyardReturnSpellGame.Returned(picked, others, you, returned), TargetsAreTheCasters: true);
        }

        await TargetedRemovalSpellGame.Board(game, you, LineText.IsA(row, "Instant"));
        var removal = new TargetedRemovalSpellFamily().Read(row, instruction);
        var printed = instruction[(instruction.IndexOf(' ') + 1)..].Split('.')[0];
        var permanents = TargetedRemovalSpellGame.Named(game, you, printed);
        var target = TargetedRemovalSpellGame.Pick(permanents, you);
        var exiles = removal is not null && TargetedRemovalSpellFamily.PartitionOf(removal) == TargetedRemovalSpellFamily.Exiles;
        // "It can't be regenerated": the shield saves it from any other destruction.
        if (instruction.Contains("can't be regenerated", StringComparison.Ordinal)) target.AddRegenerationShield();
        var expected = exiles ? ZoneType.Exile : ZoneType.Graveyard;
        // CR 608.2c: its controller "may search"; they decline, so the library is as it was for the draw.
        if (instruction.Contains(" may search their library ", StringComparison.Ordinal))
            game.Script(target.Controller!).QueueYesNo(false);
        // CR 608.2b: a copier whose own permanent is named has no legal target among what "an opponent controls".
        var copiers = casters is [_, var copier] && instruction.Contains(" an opponent controls", StringComparison.Ordinal)
            && ReferenceEquals(target.Controller, copier);
        return new([target], [.. permanents], () => ((Card)target).Zone == expected || target.IsToken && target.Zone != ZoneType.Battlefield,
            TargetsAreTheCasters: copiers);
    }

    private static bool ReturnsWhatItExiles(string instruction) =>
        instruction.StartsWith("Exile ", StringComparison.Ordinal) && instruction.Contains(" to the battlefield", StringComparison.Ordinal);

    private static int? CounterTargets(string instruction) =>
        instruction == CounterOnTarget ? 1
        : instruction.StartsWith("Support ", StringComparison.Ordinal) && instruction.EndsWith('.')
            && int.TryParse(instruction.AsSpan("Support ".Length, instruction.Length - "Support ".Length - 1), out var count)
            ? count : null;

    private static int Counters(Permanent permanent) => permanent.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne);

    // CR 608.2c, 400.7: the creature is exiled before the damage, so it takes none and comes back at the next end step.
    private static async Task ExilesThenBurns(string name, int seats)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = InHand(game, name);
        var giants = game.Players.Select(p => (Permanent)game.Place(p, "Hill Giant")).ToList();
        var saved = giants[^1];
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));

        (await game.CastAsync(you, spell, saved)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();

        saved.Zone.Should().Be(ZoneType.Exile);
        giants.Where(g => g != saved).Should().OnlyContain(g => g.Zone == ZoneType.Graveyard);

        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        saved.Zone.Should().Be(ZoneType.Battlefield);
        saved.MarkedDamage.Should().Be(0);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 601.2c, 608.2b: two targeted paragraphs, a creature for each, which may be one creature; one that left is skipped.
    private static async Task PutsACounterForEach(string name, int seats, int gone, bool same)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        var spell = InHand(game, name);
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = same ? first : (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));

        (await game.CastAsync(you, spell, first, second)).Should().BeTrue($"{name} is cast");
        game.Script(you).TargetRequestsSeen.Should().HaveCount(2).And.OnlyContain(r => r.LegalCandidates.Count == (same ? 2 : 3));
        if ((gone & 1) != 0) game.Leave(first, ZoneType.Hand);
        if ((gone & 2) != 0) game.Leave(second, ZoneType.Hand);
        await game.ResolveAsync();

        Counters(first).Should().Be((gone & 1) != 0 ? 0 : same ? 2 : 1);
        if (!same) Counters(second).Should().Be((gone & 2) != 0 ? 0 : 1);
        Counters(other).Should().Be(0);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(1, false, 2)]
    [InlineData(2, false, 4)]
    [InlineData(3, false, 2)]
    [InlineData(0, true, 2)]
    [InlineData(0, true, 4)]
    public Task CommonBond_GivesACounterForEachTargetThatIsStillLegal(int gone, bool same, int seats) =>
        PutsACounterForEach("Common Bond", seats, gone, same);

    // CR 107.3a, 121.2: the announced X is drawn, one card at a time; CR 702.51a: convoke pays part of the cost.
    private static async Task DrawsX(string name, int seats, bool convoke, bool improvise = false)
    {
        var row = Row(name);
        foreach (var x in new[] { 0, 3 })
        {
            using var game = Game(seats, name);
            var you = game.Alice;
            game.SetTurn(you);
            var spell = InHand(game, name);
            var drawn = game.Record<CardDrawnEvent>();
            var mana = SpellLines.Mana(row.ManaCost).Replace("X", "", StringComparison.Ordinal);
            game.Script(you).QueueX(x);
            if (convoke)
            {
                // A blue creature pays one {U}: mana pays the rest of the cost and X.
                var helper = (Permanent)game.Place(you, "Merfolk of the Pearl Trident");
                game.AddMana(you, mana.Remove(mana.IndexOf('U'), 1) + new string('C', x));
                (await game.ActAsync(you, new PriorityAction.CastSpell(
                    spell, [], AdditionalCosts: [new ConvokeAdditionalCost(spell, [helper])]))).Should().BeTrue($"{name} is cast");
                helper.IsTapped.Should().BeTrue("it convoked");
            }
            else if (improvise && x > 0)
            {
                var artifact = (Permanent)game.Place(you, "Bonesplitter");
                game.AddMana(you, mana + new string('C', x - 1));
                game.Script(you).QueueChoice(_ => [artifact]);
                (await game.CastAsync(you, spell)).Should().BeTrue();
                artifact.IsTapped.Should().BeTrue("it paid one generic mana of the announced X");
            }
            else
            {
                game.AddMana(you, mana + new string('C', x));
                (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast");
            }
            you.ManaPool.IsEmpty.Should().BeTrue("X was paid");
            drawn.Should().BeEmpty();
            await game.ResolveAsync();

            drawn.Should().HaveCount(x).And.OnlyContain(d => d.Player == you);
            spell.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    // CR 608.2b: with its only target illegal the spell does nothing at all, the draw included.
    [Theory]
    [InlineData("Slay", 2)]
    [InlineData("Recover", 4)]
    [InlineData("Smash", 2)]
    [InlineData("Honor", 4)]
    [InlineData("Zap", 2)]
    [InlineData("Ember Shot", 4)]
    [InlineData("Playful Shove", 2)]
    [InlineData("Repulse", 2)]
    [InlineData("Pressure Point", 4)]
    public async Task AnIllegalOnlyTarget_DrawsNothing(string name, int seats)
    {
        var row = Row(name);
        using var game = Game(seats, name);
        var you = game.Alice;
        var spell = InHand(game, name);
        var done = await Arrange(game, row, Lines(name)[0].Text, you);
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(you, SpellLines.Mana(row.ManaCost));
        game.Script(you).QueueTargets(done.Targets);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        var target = (Card)done.Targets.Should().ContainSingle().Subject;
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(target, target.Zone, ZoneType.Exile, target.Owner!);
        await game.ResolveAsync();

        drawn.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2b: of two targets one that left is skipped, the other returns and the draw happens; with none chosen only the draw.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(1, 4)]
    [InlineData(2, 2)]
    public async Task UrborgUprising_DoesWhatItStillCan(int gone, int seats)
    {
        const string name = "Urborg Uprising";
        using var game = Game(seats, name);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = InHand(game, name);
        var creatures = new[] { "Grizzly Bears", "Hill Giant" }
            .Select(creature => (Card)game.Place(you, creature, ZoneType.Graveyard)).ToList();
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        game.Script(you).QueueTargets([.. creatures]);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        using (game.Game.EnterScope())
            foreach (var card in creatures.Take(gone)) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile, you);
        await game.ResolveAsync();

        creatures.Skip(gone).Should().OnlyContain(card => card.Zone == ZoneType.Hand);
        drawn.Should().HaveCount(gone == 2 ? 0 : 1, "a spell whose every target is illegal does nothing");
    }

    [Fact]
    public async Task UrborgUprising_WithNoTargetChosen_StillDraws()
    {
        const string name = "Urborg Uprising";
        using var game = Game(2, name);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = InHand(game, name);
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        game.Script(you).QueueTargets([]);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().ContainSingle();
    }
}
