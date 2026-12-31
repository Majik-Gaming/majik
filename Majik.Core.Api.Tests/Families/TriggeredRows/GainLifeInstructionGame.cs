using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GainLifeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "gain-life";

    internal override IReadOnlyList<string> Words => ["you gain 3 life", "you may gain 1 life",
        "target player gains 3 life", "target opponent gains 2 life", "each player gains 4 life", "each opponent gains 2 life",
        "you gain that much life", "each opponent gains that much life", "you and that player each gain that much life"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at is LifeGainEventGame
        ? "CR 119.9, 603.2, 104.4b: the life gain row can repeat this event."
        : words.StartsWith("you and that player ", StringComparison.Ordinal) ? at.NoCombatDamageAmount(head) ?? at.NoNamedPlayer(head)
        : words.Contains("that much life", StringComparison.Ordinal) ? at.NoDamageAmount(head) : null;

    // A hand-written optional trigger still owns the line its own game proves.
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !line.Text.Contains(", you may gain ", StringComparison.Ordinal) || !EmbeddedCardRepository.HasFactory(card.Name)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.Contains(", you may gain ", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null
            || new TriggeredLineFamily().Read(card, line) is not { } reading
            || TriggeredLineFamily.FrameOn(card, reading) is not { Optional: true, Effect: EffectDef.GainLife } frame)
            return null;

        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var found = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card.Name);
        if (found.FirstOrDefault(item => item.Reading == reading) is not { } selected) return null;
        TriggeredLineProofTests.IsolatePrintedTrigger(game, selected, found);
        var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
        if (frame.When is TriggerDef.SelfCycles)
            await TriggeredLineGames.PlayCycling(game, table.You, table.Foe, words,
                (Card)game.Place(table.You, card.Name, ZoneType.Hand));
        else if (frame.When is TriggerDef.ObjectLeaves)
            await TriggeredLineGames.PlayDeaths(game, table.You, words, table.Put(card.Name));
        else
            await TriggeredLineGames.Play(game, table.You, table.Foe, words,
                words.EntersItself ? () => TriggeredLineProofTests.Entry(game, table, card.Name) : null,
                words.EntersItself ? null : table.Put(card.Name));
        return game.Script(table.You).YesNoAsked.Count > 0;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words.Contains("that much life", StringComparison.Ordinal) || !new InstructionGame(words).TargetsPlayer) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (words != "you gain life equal to that creature's toughness") return Watch(game, you, source, words);
        var check = Life(game, seat => seat == you ? 4 : 0);
        return times => check(times);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (!words.Contains("that much life", StringComparison.Ordinal))
            return new InstructionGame(words).Watch(game, you, source, InstructionGame.Opponent(game, you));

        var amount = HitDamage(game, source);
        var foe = InstructionGame.Opponent(game, you);
        var check = Life(game, seat => words.StartsWith("each opponent", StringComparison.Ordinal) ? seat == you ? 0 : amount
            : seat == you || seat == foe && words.StartsWith("you and ", StringComparison.Ordinal) ? amount : 0);
        return times => check(times > 0 ? 1 : 0);
    }
}
