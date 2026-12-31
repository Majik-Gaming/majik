using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class EquipmentTokenInstructionGame
{
    internal static bool Plays(TriggeredAbilityDef? frame) => frame is { When: TriggerDef.EntersSelf }
        && (frame.Effect is EffectDef.MayPay paid ? paid.Then : frame.Effect)
            is EffectDef.CreateCreatureTokens { Attachment: not null };

    internal static Task Fixture(TestGame game, LineReading reading, TriggeredAbilityDef? frame,
        bool sourceLeaves, bool doubled)
    {
        var fixture = CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment);
        if (frame is not null) fixture.WithAbility(frame);
        return Play(game, game.Alice, reading,
            () => (Permanent)game.Enter(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice)),
            sourceLeaves, doubled);
    }

    internal static Task<bool> PlayCard(TestGame game, Table table, string name, LineReading reading, bool accept = true) =>
        Play(game, table.You, reading, () => TriggeredLineProofTests.Entry(game, table, name), accept: accept);

    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.Contains("you may pay ", StringComparison.Ordinal) || !line.Contains("attach ", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null) return null;
        var reading = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card.Name)
            .SingleOrDefault(found => Plays(TriggeredLineFamily.Frame(found.Reading)));
        if (reading is null) return null;
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        return await PlayCard(game, table, card.Name, reading.Reading, accept: false);
    }

    private static async Task<bool> Play(TestGame game, Player you, LineReading reading, Func<Permanent> enter,
        bool sourceLeaves = false, bool doubled = false, bool accept = true)
    {
        var words = TriggeredLineProof.Line(reading);
        const string mayPay = "you may pay ";
        const string ifPaid = ". If you do, ";
        const string optionalAttach = ". You may attach ~ to it.";
        var effect = words[(words.IndexOf(", ", StringComparison.Ordinal) + 2)..];
        var paid = effect.StartsWith(mayPay, StringComparison.Ordinal);
        var optional = effect.EndsWith(optionalAttach, StringComparison.Ordinal);
        if (paid)
        {
            var split = effect.IndexOf(ifPaid, StringComparison.Ordinal);
            game.AddMana(you, effect[mayPay.Length..split]);
            effect = effect[(split + ifPaid.Length)..];
        }
        if (optional) game.Script(you).QueueYesNo(accept);
        var end = effect.IndexOf(optional ? optionalAttach : " attach ~ to it.", StringComparison.Ordinal);
        var creation = effect[..end];
        if (!optional)
            creation = creation[..creation.LastIndexOf(' ')].TrimEnd(',');
        var expected = TriggeredCreatureToken.Read(creation);
        Assert.NotNull(expected);

        var moves = game.Record<CardMovedEvent>();
        var source = enter();
        var script = game.Script(you);
        var otherAnswer = script.OtherDeclarativeYesNoAnswer;
        var asked = false;
        if (paid)
            script.OtherDeclarativeYesNoAnswer = question =>
            {
                if (!question.StartsWith($"{source.Name}: pay ", StringComparison.Ordinal))
                    return otherAnswer?.Invoke(question);
                asked = true;
                return accept;
            };
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        try { await game.ResolveAsync(); }
        finally { script.OtherDeclarativeYesNoAnswer = otherAnswer; }

        var entrants = moves.Where(move => move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Card).OfType<Permanent>().Where(card => card.IsToken && card != source).ToArray();
        expected.Compare(you, entrants, paid && !accept ? 0 : doubled ? 2 : 1);
        if (sourceLeaves || !accept)
            Assert.Null(source.AttachedTo);
        else
        {
            Assert.Contains(source.AttachedTo, entrants);
            Assert.Contains(source, source.AttachedTo!.Attachments);
        }
        return asked;
    }
}
