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
    internal static Task PlayReading(TestGame game, string line, TriggeredAbilityDef? frame, bool sourceLeaves)
    {
        var you = game.Alice;
        var fixture = line.Contains("enchanted creature", StringComparison.Ordinal)
            ? CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Creature("Fixture Source", "", 2, 9).WithKeyword("Reach");
        if (line.Contains("blocking creatures with flying get ", StringComparison.Ordinal)) fixture.WithKeyword("Flying");
        if (frame is not null) fixture.WithAbility(frame);
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture.Build(), you));
        return Play(game, source, line, sourceLeaves);
    }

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

    internal static Task PlayCard(TestGame game, Table table, string card, string line)
    {
        if (!line.StartsWith("Whenever enchanted creature ", StringComparison.Ordinal)) return Play(game, table.Put(card), line);
        var opponent = game.Players.Last(player => player != table.You);
        var host = new WatchedCreatureFixtures.Creature().Place(game, opponent);
        var source = AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, card, host, textRoute: false);
        return Play(game, source, line);
    }

    internal static async Task Play(TestGame game, Permanent source, string line, bool sourceLeaves = false, bool asAttacker = false)
    {
        var comma = line.IndexOf(", ", StringComparison.Ordinal);
        var (head, instruction) = (line[..comma], line[(comma + 2)..]);
        var you = source.Controller!;
        var foe = game.Players.Last(player => player != you);
        var self = head.Contains('~');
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

        var partners = Fixtures(opposite).Select(f => (Permanent: Adapt(f.Body).Place(game, asBlocker ? attacks : defends), f.Fits)).ToList();
        if (partners.Count == 1)
            partners.Add((Adapt(Fixtures(opposite)[0].Body).Place(game, asBlocker ? attacks : defends), true));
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
        var partnerChanges = partners.Select(pair => (pair.Fits, Check: change.Watch(pair.Permanent))).ToArray();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var hand = you.Zones.Hand.CardsView.Count;
        var discards = instruction.Contains(" discards ", StringComparison.Ordinal);
        var discarded = discards ? game.Place(defends, "Forest", ZoneType.Hand) : null;
        if (discarded is not null) game.Script(defends).QueueChoice(_ => [discarded]);
        var library = defends.Zones.Library.CardsView.Count;
        var damage = game.Record<DamageDealtEvent>();
        var moves = game.Record<CardMovedEvent>();
        var target = instruction.Contains("any target", StringComparison.Ordinal) ? spareBlocker : null;
        if (target is not null)
            for (var i = 0; i < pairs.Length; i++) game.Script(you).QueueTargets([target]);

        if (instruction.StartsWith("you may ", StringComparison.Ordinal))
            for (var i = 0; i < pairs.Length; i++) game.Script(you).QueueYesNo(true);

        using var scope = game.Game.EnterScope();
        BlockDeclaring.Commit([new BlockProposal(request) { Declared = block, Checked = true }], game.Game.Combat!, game.Services.EventBus);
        await DefendingPlayerDamageInAGameTests.Announce(game, attacks);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        var pairCounts = opposite.Length > 0 && !opposite.StartsWith("one or more ", StringComparison.Ordinal);
        var times = pairCounts ? partners.Count(pair => pair.Fits) : 1;
        if (instruction.Contains("for each creature blocking it", StringComparison.Ordinal)) times *= partners.Count;
        if (change.Power != 0 || change.Toughness != 0 || change.Keywords.Length != 0)
        {
            var each = instruction.StartsWith("that creature ", StringComparison.Ordinal) && (self || equipment);
            foreach (var partner in partnerChanges) partner.Check(each && partner.Fits ? 1 : 0);
            subjectChange(each || sourceLeaves && self ? 0 : times);
        }
        else if (instruction.Contains(" draw ", StringComparison.Ordinal) || instruction.StartsWith("draw ", StringComparison.Ordinal))
            Assert.Equal(hand + times * (instruction.Contains("two cards", StringComparison.Ordinal) ? 2 : 1), you.Zones.Hand.CardsView.Count);
        else if (discards)
            Assert.Equal(ZoneType.Graveyard, discarded!.Zone);
        else if (instruction.Contains(" mills ", StringComparison.Ordinal))
            Assert.Equal(library - 3 * times, defends.Zones.Library.CardsView.Count);
        else if (instruction.StartsWith("untap ", StringComparison.Ordinal))
        {
            if (self && sourceLeaves) Assert.Equal(ZoneType.Exile, subject.Zone);
            else Assert.False(subject.IsTapped);
        }
        else if (instruction.StartsWith("prevent all combat damage", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Equal(100, DamageShieldWords.Prevented(game, defends, combat: true));
            Assert.Equal(0, DamageShieldWords.Prevented(game, defends, combat: false));
        }
        else if (instruction.Contains("each attacking creature and each blocking creature", StringComparison.Ordinal))
        {
            var inCombat = attackPlan.Select(pair => pair.Item1).Concat(pairs.Select(pair => pair.Blocker)).Distinct();
            var hits = damage.Where(hit => hit.SourceCard == source).ToArray();
            Assert.Equal(inCombat.Select(creature => creature.InstanceId).Order(), hits.Select(hit => hit.TargetInstanceId).Order());
            Assert.All(hits, hit => Assert.Equal(2, hit.Amount));
        }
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
            var gain = instruction.Contains("gain ", StringComparison.Ordinal);
            var each = instruction.StartsWith("that creature's controller loses ", StringComparison.Ordinal) && self;
            var seat = gain ? you : each ? foe : subject.Controller;
            var delta = (gain ? 1 : -1) * Amount(instruction, instruction.Contains(" damage ", StringComparison.Ordinal) ? "damage" : "life");
            foreach (var player in game.Players) Assert.Equal(life[player] + (player == seat ? delta * times : 0), player.LifeTotal);
        }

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
