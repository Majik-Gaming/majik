using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DelayedCombatPrintedGame : TriggeredPartitionGame
{
    internal override string Id => DelayedObjectActionRow.CombatTriggerProof;

    internal override async Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
    {
        var line = TriggeredLineProof.Line(printed);
        var definition = line.Contains("enchanted creature", StringComparison.Ordinal)
            ? CardDefinition.Enchantment("Fixture Aura", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Creature("Fixture Source", "", 2, 8);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        await PlayLine(game, game.Alice, source, line);
    }

    internal override async Task PlayCard(TestGame first, Table table, string card)
    {
        var lines = new TriggeredLineFamily().LinesOf(card);
        var selected = lines.Where(line => new TriggeredLineProof().PartitionOf(line.Reading) == Id).ToArray();
        Assert.NotEmpty(selected);
        for (var i = 0; i < selected.Length; i++)
        {
            using var next = i == 0 ? null : Table.New(table.Variant, ScenarioKit.Library);
            var game = next ?? first;
            var at = next is null ? table : Table.Of(next);
            TriggeredLineProofTests.IsolatePrintedTrigger(game, selected[i], lines);
            await PlayLine(game, at.You, at.Put(card), TriggeredLineProof.Line(selected[i].Reading));
        }
    }

    internal override IEnumerable<string> Mutations(string line)
    {
        if (line.Contains("at end of combat", StringComparison.Ordinal))
            yield return line.Replace("at end of combat", "at the beginning of the next end step", StringComparison.Ordinal);
        else if (line.Contains("at the beginning of the next end step", StringComparison.Ordinal))
            yield return line.Replace("at the beginning of the next end step", "at end of combat", StringComparison.Ordinal);
        if (line.Contains(", destroy ", StringComparison.Ordinal))
            yield return line.Replace(", destroy ", ", return ", StringComparison.Ordinal)
                .Replace(" at end of combat", " to its owner's hand at end of combat", StringComparison.Ordinal);
        if (line.Contains("that creature", StringComparison.Ordinal))
            yield return line.Replace("that creature", "~", StringComparison.Ordinal);
        if (line.Contains("power 1 or less", StringComparison.Ordinal))
            yield return line.Replace("power 1 or less", "power 2 or less", StringComparison.Ordinal);
    }

    internal static async Task PlayLine(TestGame game, Player you, Permanent source, string line, bool asAttacker = false)
    {
        var comma = line.IndexOf(", ", StringComparison.Ordinal);
        var head = line[..comma];
        var words = line[(comma + 2)..];
        var foe = game.Players.Last(player => player != you);
        var aura = head.Contains("enchanted creature", StringComparison.Ordinal);
        var blocking = !asAttacker && head.Contains(" blocks", StringComparison.Ordinal) &&
            (!head.Contains(" attacks", StringComparison.Ordinal) || source.HasEffectiveKeyword("Defender"));
        var (active, defender) = blocking ? (foe, you) : (you, foe);
        var subject = aura ? Body(game, you, "Bearer") : source;
        if (aura) source.AttachAura(subject);
        var joined = words.StartsWith("up to one target attacking creature", StringComparison.Ordinal);
        var unrelated = Body(game, active, "Unrelated");
        var walls = head.EndsWith(" by a Wall", StringComparison.Ordinal);
        Permanent[] partners = [Body(game, blocking ? active : defender, "First", "{G}", wall: walls),
            Body(game, blocking ? active : defender, "Second", "{W}", wall: walls)];
        var filtered = head.Contains(" or white creature", StringComparison.Ordinal) || head.Contains("nonblack", StringComparison.Ordinal)
            || head.Contains("non-Wall", StringComparison.Ordinal) || head.Contains("power 1 or less", StringComparison.Ordinal) || walls;
        var mismatch = Body(game, blocking ? active : defender, "Outside the filter", "{B}", power: 2, wall: !walls);
        var paired = head.Contains("blocks a ", StringComparison.Ordinal) || head.Contains("becomes blocked by ", StringComparison.Ordinal);
        if (!paired) partners = [partners[0]];
        var combatants = filtered ? partners.Append(mismatch).ToArray() : partners;
        if (joined) game.Script(you).QueueTargets([unrelated]);
        var moves = game.Record<CardMovedEvent>();
        var attacks = blocking ? combatants.Select(card => (card, (object)defender)).ToArray()
            : joined ? [(subject, defender), (unrelated, defender)] : [(subject, defender)];
        await WatchedAttackCohortInAGameTests.Declare(game, active, attacks);
        await game.ResolveAsync();
        if (joined)
        {
            Assert.Equal(3, unrelated.GetEffectivePower());
            Assert.True(unrelated.HasEffectiveKeyword("Trample"));
        }

        if (blocking || head.Contains("becomes blocked", StringComparison.Ordinal))
        {
            using var scope = game.Game.EnterScope();
            if (blocking && combatants.Length > 1)
                game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(subject, combatants.Length - 1));
            var blocks = combatants.Select(card => blocking ? new BlockerDeclaration(subject, card) : new(card, subject)).ToArray();
            var proposal = new BlockPlan(blocks);
            var request = new BlockRequest(defender, [.. attacks.Select(attack => attack.Item1)],
                [.. blocks.Select(block => block.Blocker).Distinct()]);
            Assert.Null(request.Check(proposal));
            BlockDeclaring.Commit([new BlockProposal(request) { Declared = proposal, Checked = true }], game.Game.Combat!,
                game.Services.EventBus);
            await DefendingPlayerDamageInAGameTests.Announce(game, active);
            await game.ResolveAsync();
        }

        var destination = words.Contains("owner's library", StringComparison.Ordinal) ? ZoneType.Library
            : words.Contains("return ", StringComparison.OrdinalIgnoreCase) ? ZoneType.Hand : ZoneType.Graveyard;
        Permanent[] expected = joined ? [unrelated] : aura && !paired ? [subject, source]
            : words.Contains("that creature", StringComparison.Ordinal) || words.Contains("the other creature", StringComparison.Ordinal)
                || words.Contains("that Wall", StringComparison.Ordinal)
                ? partners : [source];
        Assert.All(expected, card => Assert.True(card.IsPresentOnBattlefield));
        Assert.DoesNotContain(moves, move => expected.Contains(move.Card) && move.FromZone == ZoneType.Battlefield);
        Assert.Equal(paired ? partners.Length : 1, game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
            .Count(trigger => trigger.Source == source));
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        if (words.Contains("at the beginning of the next end step", StringComparison.Ordinal))
        {
            Assert.All(expected, card => Assert.True(card.IsPresentOnBattlefield));
            await game.BeginStepAsync(StepStateType.End);
        }
        foreach (var permanent in expected)
        {
            Assert.Equal(destination, permanent.Zone);
            Assert.Single(moves, move => move.Card == permanent && move.FromZone == ZoneType.Battlefield);
            if (destination == ZoneType.Hand) Assert.Contains(permanent, permanent.Owner!.Zones.Hand.CardsView);
            if (destination == ZoneType.Library) Assert.Same(permanent, permanent.Owner!.Zones.Library.CardsView[0]);
        }
        Assert.True(mismatch.IsPresentOnBattlefield);
        if (!joined) Assert.True(unrelated.IsPresentOnBattlefield);
        if (!expected.Contains(source)) Assert.True(source.IsPresentOnBattlefield);
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>(),
            trigger => trigger.Source == source);
    }

    private static Permanent Body(TestGame game, Player owner, string name, string mana = "", int power = 1, bool wall = false)
    {
        var body = CardDefinition.Creature(name, mana, power, 12).WithKeyword("Reach");
        if (wall) body.WithSubtype(CardSubtype.Wall);
        return (Permanent)game.Place(owner, DefinitionBuild.Build(body.Build(), owner));
    }
}
