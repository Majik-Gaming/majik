using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using BlockRequest = Majik.Core.Combat.BlockRequest;
using Majik.Core.Combat.Declarations;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class BlockChangePrintedGame
{
    internal static async Task PlayReading(TestGame game, string line, TriggeredAbilityDef? frame, bool sourceLeaves, bool doubled = false)
    {
        await PlayOnBoard(game, false);
        if (GivesWhenBlockingOrBlocked(line))
        {
            using var onAttack = WatchedAttackCohortInAGameTests.Seats(game.Players.Count);
            await PlayOnBoard(onAttack, false, asAttacker: true);
        }
        if (line.Contains("one or more colorless creatures", StringComparison.Ordinal))
        {
            using var near = WatchedAttackCohortInAGameTests.Seats(game.Players.Count);
            await PlayOnBoard(near, true);
        }

        Task PlayOnBoard(TestGame scenario, bool noMatch, bool asAttacker = false)
        {
            var you = scenario.Alice;
            var fixture = line.StartsWith("Whenever enchanted creature ", StringComparison.Ordinal)
                ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
                : line.StartsWith("Whenever equipped creature ", StringComparison.Ordinal)
                    ? CardDefinition.Artifact("Fixture Source", "").WithSubtype(CardSubtype.Equipment)
                    : CardDefinition.Creature("Fixture Source", "", 2, 9).WithKeyword("Reach");
            if (line.Contains("blocking creatures with flying get ", StringComparison.Ordinal)) fixture.WithKeyword("Flying");
            if (frame is not null) fixture.WithAbility(frame);
            var source = (Permanent)scenario.Place(you, DefinitionBuild.Build(fixture.Build(), you));
            return Play(scenario, source, line, sourceLeaves, asAttacker: asAttacker, noMatch: noMatch, doubled: doubled);
        }
    }

    private static bool GivesWhenBlockingOrBlocked(string line) =>
        line.Contains(" blocks or becomes blocked, ", StringComparison.Ordinal)
        && GainControlInstructionGame.Reads(line);

    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.Contains(", you may ", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null
            || new TriggeredLineFamily().Read(card, line) is not { } reading
            || TriggeredLineFamily.FrameOn(card, reading) is not { Optional: true, When: TriggerDef.BlockChange }) return null;

        var lines = new TriggeredLineFamily().LinesOf(card.Name);
        if (lines.FirstOrDefault(item => item.Reading == reading) is not { } selected) return null;
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        TriggeredLineProofTests.IsolatePrintedTrigger(game, selected, lines);
        await PlayCard(game, table, card.Name, TriggeredLineProof.Line(reading));
        return game.Script(table.You).YesNoAsked.Count > 0;
    }

    internal static async Task PlayCard(TestGame game, Table table, string card, string line)
    {
        if (!line.StartsWith("Whenever enchanted creature ", StringComparison.Ordinal))
        {
            await Play(game, table.Put(card), line);
            if (GivesWhenBlockingOrBlocked(line))
            {
                using var onAttack = WatchedAttackCohortInAGameTests.Seats(game.Players.Count);
                await Play(onAttack, Table.Of(onAttack).Put(card), line, asAttacker: true);
            }
            return;
        }
        var opponent = game.Players.Last(player => player != table.You);
        var host = new WatchedCreatureFixtures.Creature().Place(game, opponent);
        var source = AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, card, host, textRoute: false);
        await Play(game, source, line);
    }

    internal static async Task Play(TestGame game, Permanent source, string line, bool sourceLeaves = false, bool asAttacker = false, bool noMatch = false, bool doubled = false)
    {
        var comma = line.IndexOf(", ", StringComparison.Ordinal);
        var (head, instruction) = (line[..comma], line[(comma + 2)..]);
        var you = source.Controller!;
        var foe = game.Players.Last(player => player != you);
        var self = head.Contains('~') || head.StartsWith("Whenever this creature ", StringComparison.Ordinal);
        var aura = head.Contains("enchanted creature", StringComparison.Ordinal);
        var equipment = head.Contains("equipped creature", StringComparison.Ordinal);
        var unblocked = head.EndsWith("isn't blocked", StringComparison.Ordinal);
        var asBlocker = !asAttacker && head.Contains(" blocks", StringComparison.Ordinal);
        var attacks = asBlocker ? foe : you;
        var defends = asBlocker ? you : foe;
        // The bearer can be a creature the Aura's controller does not control (CR 303.4e).
        if (aura) (attacks, defends) = (defends, attacks);
        var verb = head.IndexOf(asBlocker || asAttacker ? " blocks" : unblocked ? " attacks" : " becomes blocked", StringComparison.Ordinal);
        if (asBlocker && head[..verb].EndsWith(" attacks or", StringComparison.Ordinal)) verb -= " attacks or".Length;
        var by = head.IndexOf(" by ", StringComparison.Ordinal);
        var opposite = by < 0 ? "" : head[(by + " by ".Length)..];
        if (asBlocker && by < 0 && head.IndexOf(" blocks ", StringComparison.Ordinal) is >= 0 and var blocking
            && !head.AsSpan(blocking).StartsWith(" blocks or ", StringComparison.Ordinal))
            opposite = head[(blocking + " blocks ".Length)..];
        var watched = Fixtures(aura || equipment ? "" : head[..verb]).First(f => f.Fits).Body;
        var subject = self ? source : source.Enchanted as Permanent ?? watched.Place(game, asBlocker ? defends : attacks);
        if (aura && source.Enchanted is null) source.AttachAura(subject);
        if (equipment) source.AttachTo(subject);

        if (source.Name is "Merchant Ship" or "Giant Shark")
        {
            game.Place(you, "Island");
            game.Place(foe, "Island");
        }

        var witnesses = Fixtures(opposite);
        if (noMatch) witnesses = witnesses.Where(witness => !witness.Fits).ToArray();
        var partners = witnesses.Select(f => (Permanent: Adapt(f.Body).Place(game, asBlocker ? attacks : defends), f.Fits)).ToList();
        if (partners.Count == 1)
            partners.Add((Adapt(witnesses[0].Body).Place(game, asBlocker ? attacks : defends), witnesses[0].Fits));
        var spareAttacker = new WatchedCreatureFixtures.Creature().Place(game, attacks);
        var spareBlocker = new WatchedCreatureFixtures.Creature().Place(game, defends);
        var attackPlan = asBlocker ? partners.Select(pair => (pair.Permanent, (object)defends)).ToArray()
            : new[] { (subject, (object)defends), (spareAttacker, defends) };
        await WatchedAttackCohortInAGameTests.Declare(game, attacks, attackPlan);
        await game.ResolveAsync();
        if (asBlocker) game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(subject, partners.Count - 1));
        var pairs = asBlocker ? partners.Select(pair => new BlockerDeclaration(subject, pair.Permanent)).ToArray()
            : unblocked ? [new(spareBlocker, spareAttacker)] : partners.Select(pair => new BlockerDeclaration(pair.Permanent, subject)).ToArray();
        var block = new BlockPlan(pairs);
        var request = new BlockRequest(defends, [.. attackPlan.Select(p => p.Item1)], [.. pairs.Select(p => p.Blocker).Distinct()]);
        Assert.Null(request.Check(block));
        var change = TurnChangeWords.Of(instruction);
        var subjectChange = change.Watch(subject);
        var partnerChanges = partners.Select(pair => (pair.Fits, pair.Permanent, Check: change.Watch(pair.Permanent))).ToArray();
        var colors = ColorChangeWitness.Read(instruction);
        var colorChanges = colors is null ? [] : partners.Select(pair => (pair.Fits, Watch: colors.Watch(pair.Permanent))).ToArray();
        var subjectColor = colors?.Watch(subject);
        var doubledCounters = doubled && Regex.IsMatch(instruction, @" counters? on ");
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var hand = you.Zones.Hand.CardsView.Count;
        var discards = instruction.Contains(" discards ", StringComparison.Ordinal);
        var discarded = discards ? game.Place(defends, "Forest", ZoneType.Hand) : null;
        if (discarded is not null) game.Script(defends).QueueChoice(_ => [discarded]);
        var library = defends.Zones.Library.CardsView.Count;
        var colorlessGroup = opposite == "one or more colorless creatures";
        var firings = colorlessGroup ? game.Record<TriggeredAbilityTriggeredEvent>() : null;
        var damage = game.Record<DamageDealtEvent>();
        var moves = game.Record<CardMovedEvent>();
        var energy = you.EnergyCounters;
        var sacrificing = SacrificeInstructionGame.Read(instruction.TrimEnd('.'))?.Watch(game, you, defends);
        var shields = subject.RegenerationShieldCount;
        var words = instruction.StartsWith("you may ", StringComparison.Ordinal) ? instruction["you may ".Length..] : instruction;
        var returned = NamedGraveyardReturnObserver.Reads(instruction.TrimEnd('.'))
            ? new NamedGraveyardReturnObserver(game, you, instruction.TrimEnd('.')) : null;
        var shieldFires = false;
        var shield = words.StartsWith(DamageMatchPhrase.Prefix, StringComparison.OrdinalIgnoreCase)
            ? PreventCombatDamageSpellGame.ArrangeDamage(game, [you], foe, words, self: source,
                resolved: () => shieldFires, preview: true,
                combatants: [.. attackPlan.Select(pair => pair.Item1), .. pairs.Select(pair => pair.Blocker)])
            : null;
        if (shield is not null)
            for (var i = 0; i < pairs.Length; i++) shield.QueueTargets(game.Script(you));
        var target = instruction.Contains("target attacking creature", StringComparison.Ordinal) ? partners[0].Permanent
            : instruction.Contains("any target", StringComparison.Ordinal) ? spareBlocker : null;
        var gives = GainControlInstructionGame.Reads(instruction);
        if (gives) GainControlInstructionGame.QueuePlayer(game, you, instruction);
        if (target is not null)
            for (var i = 0; i < pairs.Length; i++) game.Script(you).QueueTargets([target]);

        if (instruction.StartsWith("you may ", StringComparison.Ordinal))
            for (var i = 0; i < pairs.Length; i++) game.Script(you).QueueYesNo(true);

        using var scope = game.Game.EnterScope();
        BlockDeclaring.Commit([new BlockProposal(request) { Declared = block, Checked = true }], game.Game.Combat!, game.Services.EventBus);
        await DefendingPlayerDamageInAGameTests.Announce(game, attacks);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        // CR 608.2h: resolve against the current combatants, including those this damage will kill.
        var combatantIds = instruction.Contains("each attacking creature and each blocking creature", StringComparison.Ordinal)
            ? attackPlan.Select(pair => pair.Item1).Concat(pairs.Select(pair => pair.Blocker))
                .Where(creature => creature.IsPresentOnBattlefield).Select(creature => creature.InstanceId).Distinct().Order().ToArray()
            : null;
        var originalSize = (subject.GetEffectivePower(), subject.GetEffectiveToughness());
        var matching = partners.LastOrDefault(pair => pair.Fits).Permanent;
        var copiedSize = matching is null ? originalSize : (matching.GetEffectivePower(), matching.GetEffectiveToughness());
        await game.ResolveAsync();

        var pairCounts = opposite.Length > 0 && !opposite.StartsWith("one or more ", StringComparison.Ordinal);
        var times = pairCounts ? partners.Count(pair => pair.Fits) : noMatch ? 0 : 1;
        if (instruction.Contains("for each creature blocking it", StringComparison.Ordinal)
            || instruction.Contains("for each creature it's blocking", StringComparison.Ordinal))
        {
            var beyondFirst = instruction.Contains("beyond the first", StringComparison.Ordinal);
            times *= beyondFirst ? Math.Max(0, partners.Count - 1) : partners.Count;
        }
        if (firings is not null) Assert.Equal(noMatch ? 0 : 1, firings.Count(entry => entry.Ability.Source == source));
        if (gives)
        {
            var recipient = GainControlInstructionGame.Recipient(game, you, instruction);
            Assert.Same(times > 0 && !sourceLeaves ? recipient : you, subject.Controller);
            if (times > 0 && recipient != you && !sourceLeaves)
                Assert.False(Majik.Core.Combat.CombatStatus.IsAttackingOrBlocking(subject));
        }
        else if (change.Power != 0 || change.Toughness != 0 || change.Keywords.Length != 0)
        {
            var each = instruction.StartsWith("that creature ", StringComparison.Ordinal) && (self || equipment);
            foreach (var partner in partnerChanges)
                partner.Check(each && partner.Fits ? CounterMultiplier(partner.Permanent) : 0);
            subjectChange(each || sourceLeaves && self ? 0 : times * CounterMultiplier(subject));
        }
        else if (subjectColor is { } ownColor)
        {
            Assert.Equal(ownColor.Expected(0), ownColor.Seen());
            foreach (var (fits, witness) in colorChanges)
                Assert.Equal(witness.Expected(fits && times > 0 ? 1 : 0), witness.Seen());
        }
        else if (instruction.EndsWith("base power and toughness become equal to that creature's power and toughness until end of turn.", StringComparison.Ordinal)
            || instruction.EndsWith("base power and toughness become equal to that creature's power and toughness until end of turn", StringComparison.Ordinal))
        {
            if (!sourceLeaves)
                Assert.Equal(times > 0 ? copiedSize : originalSize,
                    (subject.GetEffectivePower(), subject.GetEffectiveToughness()));
        }
        else if (instruction.Contains(" draw ", StringComparison.Ordinal) || instruction.StartsWith("draw ", StringComparison.Ordinal))
            Assert.Equal(hand + times * (instruction.Contains("two cards", StringComparison.Ordinal) ? 2 : 1), you.Zones.Hand.CardsView.Count);
        else if (discards)
            Assert.Equal(ZoneType.Graveyard, discarded!.Zone);
        else if (sacrificing is not null)
            sacrificing(times);
        else if (instruction.Contains(" mills ", StringComparison.Ordinal))
            Assert.Equal(library - 3 * times, defends.Zones.Library.CardsView.Count);
        else if (instruction.StartsWith("untap ", StringComparison.Ordinal))
        {
            if (self && sourceLeaves) Assert.Equal(ZoneType.Exile, subject.Zone);
            else Assert.False(subject.IsTapped);
        }
        else if (instruction.StartsWith("sacrifice ~", StringComparison.Ordinal))
        {
            Assert.Equal(sourceLeaves ? ZoneType.Exile : times > 0 ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
            if (aura) Assert.True(subject.IsPresentOnBattlefield);
        }
        else if (instruction.StartsWith("regenerate ", StringComparison.Ordinal))
        {
            Assert.Equal(shields + (sourceLeaves ? 0 : times), subject.RegenerationShieldCount);
            Assert.All(partners, partner => Assert.Equal(0, partner.Permanent.RegenerationShieldCount));
        }
        else if (instruction.StartsWith("you get {E}", StringComparison.Ordinal))
            Assert.Equal(energy + times, you.EnergyCounters);
        else if (instruction.StartsWith("that creature doesn't untap", StringComparison.Ordinal))
        {
            foreach (var (partner, fits) in partners)
                Assert.Equal(fits, UntapStepRestrictions.ShouldSkipUntap(partner, attacks));
            Assert.False(UntapStepRestrictions.ShouldSkipUntap(subject, defends));
            Assert.False(UntapStepRestrictions.ShouldSkipUntap(spareAttacker, attacks));
            await game.RunTurnAsync(attacks, turn: 2);
            Assert.All(partners, partner => Assert.Equal(partner.Fits, partner.Permanent.IsTapped));
            await game.RunTurnAsync(attacks, turn: 3);
            Assert.All(partners, partner => Assert.False(partner.Permanent.IsTapped));
        }
        else if (shield is not null)
        {
            shieldFires = times > 0;
            await shield.Then();
            Assert.Equal(shield.ExpectedResult(), shield.Observe());
        }
        else if (combatantIds is not null)
        {
            var hits = damage.Where(hit => hit.SourceCard == source).ToArray();
            Assert.Equal(combatantIds, hits.Select(hit => hit.TargetInstanceId).Order());
            Assert.All(hits, hit => Assert.Equal(2, hit.Amount));
        }
        else if (returned is not null)
            returned.Check(times);
        else if (instruction.Contains("return it ", StringComparison.Ordinal))
        {
            if (self && sourceLeaves) Assert.Equal(ZoneType.Exile, subject.Zone);
            else
            {
                Assert.Contains(moves, move => move.Card == subject && move.ToZone == ZoneType.Hand);
                if (!subject.IsToken) Assert.Contains(subject, subject.Owner!.Zones.Hand.CardsView);
            }
        }
        else if (instruction.StartsWith("destroy ", StringComparison.Ordinal))
        {
            var other = instruction.Contains("that creature", StringComparison.Ordinal)
                || instruction.Contains("the blocking creature", StringComparison.Ordinal)
                || instruction.Contains("the attacking creature", StringComparison.Ordinal);
            foreach (var pair in partners)
                Assert.Equal(other && pair.Fits, !pair.Permanent.IsPresentOnBattlefield);
            Assert.Equal(other, subject.IsPresentOnBattlefield);
        }
        else if (target is not null)
            Assert.Equal(Amount(instruction, "damage") * times, target.MarkedDamage);
        else if (instruction.Contains("damage to it", StringComparison.Ordinal))
            Assert.Equal(Amount(instruction, "damage") * times, subject.MarkedDamage);
        else
        {
            var gains = Regex.Match(instruction, @"(?:^| )gain(?:s)? (\d+) life");
            var loss = Regex.Match(instruction, @"(?:loses?|takes?) (\d+) life|(\d+) damage");
            Assert.True(gains.Success || loss.Success, instruction);
            var gained = gains.Success ? int.Parse(gains.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            var lost = loss.Success ? int.Parse(loss.Groups[1].Success ? loss.Groups[1].Value : loss.Groups[2].Value,
                CultureInfo.InvariantCulture) : 0;
            var each = instruction.StartsWith("that creature's controller loses ", StringComparison.Ordinal) && self;
            var harmed = each ? foe : subject.Controller;
            foreach (var player in game.Players)
                Assert.Equal(life[player] + ((player == you ? gained : 0) - (player == harmed ? lost : 0)) * times, player.LifeTotal);
        }

        int CounterMultiplier(Permanent creature) => doubledCounters && creature.Controller == you ? 2 : 1;

        WatchedCreatureFixtures.Creature Adapt(WatchedCreatureFixtures.Creature body) =>
            body with { Power = 0, Toughness = 12,
                Keyword = !asBlocker && subject.HasEffectiveKeyword("Flying") ? "Reach" : body.Keyword };
    }

    private static int Amount(string instruction, string word) =>
        int.Parse(Regex.Match(instruction, $@"(\d+) {word}").Groups[1].Value, CultureInfo.InvariantCulture);

    private static IReadOnlyList<(WatchedCreatureFixtures.Creature Body, bool Fits)> Fixtures(string noun)
    {
        var singular = noun.Replace("one or more Orcs", "an Orc", StringComparison.Ordinal)
            .Replace("black creatures", "black creature", StringComparison.Ordinal);
        var witnesses = WatchedCreatureFixtures.For(singular);
        if (singular.Contains("blue and/or black creature", StringComparison.Ordinal))
            return [(witnesses[0].Body with { Mana = "{U}" }, true), (witnesses[0].Body with { Mana = "{B}" }, true),
                (witnesses[0].Body, false)];
        if (singular.Contains("black or red creature", StringComparison.Ordinal))
            return [(witnesses[0].Body with { Mana = "{B}" }, true), (witnesses[0].Body with { Mana = "{R}" }, true),
                (witnesses[0].Body, false)];
        if (noun == "one or more colorless creatures")
            return [(new(), true), (new(Mana: "{2}"), true), (new(Mana: "{U}"), false)];
        if (noun == "one or more black creatures")
            return [(witnesses[0].Body with { Mana = "{B}" }, true), (witnesses[0].Body with { Mana = "{B}" }, true),
                (witnesses[0].Body, false)];
        if (singular.Contains("black creature", StringComparison.Ordinal))
            return [(witnesses[0].Body with { Mana = "{B}" }, true), (witnesses[0].Body, false)];
        if (singular.Contains("with defender", StringComparison.Ordinal))
            return [(witnesses[0].Body with { Keyword = "Defender" }, true), (witnesses[0].Body, false)];
        return witnesses;
    }
}
