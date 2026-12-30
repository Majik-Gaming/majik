using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A family's proof plays every card that prints the family's line, and a
/// card's other lines may ask its controller something on the way (a target
/// for what it does as it enters, or as it is tapped for mana). The answers
/// here let the game go on; what those other lines do is their own proof's.
/// </summary>
internal static class OtherLines
{
    private static readonly PumpUntilEndOfTurnFamily EntryPump = new();
    private static readonly PutCountersOnTargetFamily EntryCounters = new();

    /// <summary>
    /// Games about another line choose Servos for a fabricate trigger nobody scripted (CR 702.123a). Only that
    /// keyword, and only its controller: any other question without an answer still fails the game.
    /// </summary>
    // A "you may" a game of another line meets on the way: fabricate, and a death that offers a card.
    private static bool IsDeclined(TriggeredAbility resolving) => resolving.KeywordName == Fabricate.Keyword
        || resolving.Program is TriggerProgram.FrameProgram { Frame: { Optional: true, When: TriggerDef.ObjectLeaves } };

    public static void DeclineUnscriptedFabricate(TestGame game)
    {
        foreach (var player in game.Players)
            game.Script(player).OtherOptionalAnswer = () =>
                game.Services.Stack.CurrentlyResolving is TriggeredAbility resolving && IsDeclined(resolving)
                && ReferenceEquals(resolving.Controller, player) ? false : null;
    }

    /// <summary>A game of another line attacks without paying the optional exert cost (CR 508.1g).</summary>
    public static void DeclineUnscriptedExert(TestGame game)
    {
        foreach (var player in game.Players)
        {
            var script = game.Script(player);
            var other = script.OtherDeclarativeYesNoAnswer;
            script.OtherDeclarativeYesNoAnswer = prompt =>
                prompt.StartsWith("Exert ", StringComparison.Ordinal) ? false : other?.Invoke(prompt);
        }
    }

    /// <summary>Decline the extra attackers before the printed combat-damage ability is played (CR 702.116a).</summary>
    internal static void DeclineMyriad(TestGame game, Player controller, Player defender, IEnumerable<Permanent> attackers)
    {
        var firings = attackers.Sum(attacker => attacker.Abilities.OfType<TriggeredAbility>()
            .Count(trigger => trigger.KeywordName == Myriad.Keyword));
        if (firings == 0) return;
        var otherOpponents = game.Players.Count(player => !player.HasLost && player != defender
            && game.Game.AreOpponents(controller.Id, player.Id));
        for (var i = 0; i < firings * otherOpponents; i++)
            game.Script(controller).QueueYesNo(false);
    }

    /// <summary>Declines an optional entry search while the game proves a different printed line.</summary>
    internal static void DeclineUnscriptedEntrySearch(TestGame game)
    {
        foreach (var player in game.Players)
            game.Script(player).OtherOptionalAnswer = () =>
                game.Services.Stack.CurrentlyResolving is TriggeredAbility
                {
                    Program: TriggerProgram.FrameProgram
                    {
                        Frame: { Optional: true, When: TriggerDef.EntersSelf, Effect: EffectDef.SearchForLands },
                    },
                } resolving && ReferenceEquals(resolving.Controller, player) ? false : null;
    }

    /// <summary>
    /// A probe that enters is something the card's other trigger may offer to copy. Only that offer, made by
    /// <paramref name="source"/> to its controller, is declined: any other question without an answer still fails.
    /// </summary>
    public static void DeclineUnscriptedCopyOffer(TestGame game, Permanent source)
    {
        foreach (var player in game.Players)
            game.Script(player).OtherOptionalAnswer = () =>
                game.Services.Stack.CurrentlyResolving is TriggeredAbility resolving
                && ReferenceEquals(resolving.Source, source)
                && ReferenceEquals(resolving.Controller, player)
                && (EmbeddedCardRepository.Shared.GetByName(source.Name)?.OracleText?.Contains("become a copy of it", StringComparison.Ordinal) ?? false)
                    ? false : null;
    }

    /// <summary>A creature in a combat game may attack, deal damage, die or reach a step of its controller's turn: what
    /// its own ability does then is that line's game (CR 603.2). Combat keywords keep their triggers. Echo has
    /// separate upkeep games (CR 702.30a).</summary>
    public static void SilenceOwnEvents(TestGame game) =>
        game.Services.Triggers.AddAbilitySuppression(typeof(OtherLines), ability => ability is TriggeredAbility
        {
            Definition.If: ConditionDef.EchoAcquisition,
        } or TriggeredAbility
        {
            KeywordName: null,
            Program: TriggerProgram.FrameProgram
            {
                Frame: { When: TriggerDef.DiesSelf or TriggerDef.AttacksSelf or TriggerDef.CombatDamageSelf or TriggerDef.YourStep
                    or TriggerDef.EntersOrDiesSelf or TriggerDef.AttacksOrBlocksSelf
                    or TriggerDef.DamageReceivedSelf or TriggerDef.EachUpkeep }
                    or { When: TriggerDef.EntersOrAttacksSelf, Targets.Count: > 0 },
            },
        });

    /// <summary>Activation proofs isolate the printed cost and effect. Separate games play the sibling sacrifice
    /// firing above that activation (CR 603.3b).</summary>
    internal static void SilenceSacrificeSiblings(TestGame game, object fixture, Permanent source, Seq<CostDef> costs)
    {
        if (costs.Any(cost => cost is CostDef.Sacrifice or CostDef.SacrificeSelf))
            game.Services.Triggers.AddAbilitySuppression(fixture, trigger => trigger is TriggeredAbility
                { Definition.When: TriggerDef.Sacrifices } && ReferenceEquals(trigger.Source, source));
    }

    public static void Answer(TestGame game, CardEntity row) => Answer(game, row, game.Alice, game.Bob);

    /// <summary>Queues <paramref name="you"/>'s answers for the prompts of <paramref name="row"/>'s
    /// other lines: the opponent for a line that targets a player, and a
    /// creature card in your graveyard for one that targets such a card, and
    /// a creature outside the test's combat for a targeted entry pump or a counter put on a target creature.</summary>
    public static void Answer(TestGame game, CardEntity row, Player you, Player opponent)
    {
        var text = row.OracleText ?? "";
        if (text.Contains("target opponent", StringComparison.Ordinal) || text.Contains("target player", StringComparison.Ordinal))
        {
            for (var i = 0; i < 3; i++) game.Script(you).QueueTargets([opponent]);
        }
        else if (text.Contains("card from your graveyard", StringComparison.Ordinal))
        {
            var bears = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueTargets([bears]);
        }

        if (PumpUntilEndOfTurnFamily.MayRead(text))
            foreach (var line in PrintedLines.Of(row).Where(line => EntryPump.Read(row, line.RecordText) is not null))
            {
                var bystander = game.Place(opponent, "Grizzly Bears");
                game.Script(you).QueueTargets([bystander]);
            }

        // A spell of the test's sets off a line that changes a target until end of turn: a creature outside the test.
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"noncreature spell, (you may pay [^.]*\. If you do, )?target creature gains"))
            game.Script(you).QueueTargets([game.Place(opponent, "Grizzly Bears")]);
        if (text.Contains("noncreature spell, target creature you control can't", StringComparison.Ordinal))
            game.Script(you).QueueTargets([game.Place(you, "Grizzly Bears")]);

        if (!PutCountersOnTargetFamily.MayRead(text)) return;
        foreach (var reading in PrintedLines.Of(row).Select(line => EntryCounters.Read(row, line.RecordText)).OfType<LineReading>())
        {
            if (PutCountersOnTargetProof.Partition(reading) == PutCountersOnTargetFamily.Enters)
                game.Script(you).QueueTargets([game.Place(opponent, "Grizzly Bears")]);
            else
            {
                var frame = PutCountersOnTargetFamily.Frame(reading)!;
                game.Script(you).QueueTargets(PutCountersOnTargetProof.ArrangeTargets(game, you, frame.Targets[0]));
            }
        }
    }
}
