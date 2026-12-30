using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfCastEventGame : TriggerEventGame
{
    internal override string Id => "self-cast";
    internal override IReadOnlyList<string> Heads => [SelfCastTriggerFamily.Head];
    internal override ZoneType SourceStartsIn => ZoneType.Hand;
    internal override bool ItNamesSource => true;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is OptionalTopRevealLifeLossInstructionGame or SearchInstructionGame
            || then is JoinedInstructionGame joined && joined.UsesOnlyController(words)
            || then is CopyCastInstructionGame && words == CopyCastRow.OwnCast
            || then is ExileTargetInstructionGame ? null
            : "CR 601.2i, 707.10: this row proves a search, the top-card reveal, a targeted exile, and copying the spell with its original targets.";

    internal override void Prepare(CardDefinitionBuilder fixture) => fixture.WithKeyword("Flash");

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        game.SetTurn(you);
        var bystander = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(you, "1G");
        Assert.True(await game.CastAsync(you, bystander));
        await game.ResolveAsync();
        source.SetPrintedManaCost("{0}");
        await Cast(game, you, source);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    internal static async Task<Spell> Cast(TestGame game, Player caster, Card card, params object[] targets)
    {
        if (card.Zone != ZoneType.Exile && card.Owner == caster)
            return await CannotBeCounteredGames.Cast(game, caster, card, card.ManaCost, targets);

        if (card.Zone == ZoneType.Hand)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile, card.Owner);
        }
        ExilePlayPermission.GrantUntil(card, caster, PermittedCastPrice.ItsManaCost, ExilePlayExpiry.EndOfTurn,
            game.Services.EventBus);
        game.AddMana(caster, card.ManaCost);
        game.SetTurn(caster);
        var offer = Assert.Single(OfferedPriorityActions.For(game.Context(caster), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>(), action => action.Card == card);
        Assert.True(await game.ActAsync(caster, offer));
        return Assert.IsType<Spell>(game.Services.Stack.Top);
    }

    internal static Task PlayReading(TestGame game, TriggeredAbilityDef? frame, bool sourceLeaves, string? search = null)
    {
        var fixture = CardDefinition.Artifact("Fixture Self-Cast", "{1}");
        if (frame is not null) fixture.WithAbility(frame);
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture.Build(), game.Alice), ZoneType.Hand);
        return Play(game, game.Alice, card, sourceLeaves, copyTrigger: false, search);
    }

    internal static Task PlayCard(TestGame game, Table table, string name, string? search = null)
    {
        // The third-seat variant casts permanent spells on that seat's main phase (CR 117.1a).
        game.SetTurn(table.You);
        var card = game.Place(table.Owner, name, ZoneType.Hand);
        return Play(game, table.You, card, sourceLeaves: false, copyTrigger: table.Variant == Variant.Copy, search);
    }

    /// <summary>A card's own "exile ... target ... permanent" line: the targets leave, a permanent the words leave out
    /// stays, and the spell still resolves (CR 601.2i, 603.3d).</summary>
    internal static async Task PlayExile(TestGame game, Table table, string name, string words)
    {
        game.SetTurn(table.You);
        var card = game.Place(table.Owner, name, ZoneType.Hand);
        var picks = words.Contains(" two ", StringComparison.Ordinal) ? 2 : 1;
        var victims = Enumerable.Range(0, picks).Select(_ => (ICard)game.Place(table.Foe, "Grizzly Bears")).ToArray();
        var colorless = game.Place(table.Foe, "Ornithopter");
        game.Script(table.You).QueueTargets([.. victims]);

        await Cast(game, table.You, card);
        if (table.Variant == Variant.Copy) await CopyTrigger(game, table.You);
        await game.ResolveAsync();

        Assert.All(victims, victim => Assert.Equal(ZoneType.Exile, victim.Zone));
        Assert.Equal(ZoneType.Battlefield, colorless.Zone);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
    }

    private static async Task Play(TestGame game, Player you, Card source, bool sourceLeaves, bool copyTrigger, string? search)
    {
        Action<int>? checkSearch = null;
        if (search is not null)
        {
            var observer = new QualifiedLibrarySearchObserver(search);
            observer.Arrange(game, you);
            checkSearch = observer.Watch(game, you);
            if (search.StartsWith("you may ", StringComparison.Ordinal))
            {
                game.Script(you).QueueYesNo(true);
                if (copyTrigger) game.Script(you).QueueYesNo(true);
            }
        }

        var copies = game.Record<SpellCopiedEvent>();
        var original = await Cast(game, you, source);
        if (sourceLeaves)
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        if (copyTrigger) await CopyTrigger(game, you);
        await game.ResolveAsync();
        if (checkSearch is not null)
        {
            checkSearch(copyTrigger ? 2 : 1);
            return;
        }
        Assert.Equal(copyTrigger ? 2 : 1, copies.Count);
        Assert.All(copies, copy => Assert.Same(you, copy.Spell.Controller));
        Assert.Equal(copies.Count, you.Zones.Battlefield.CardsView
            .Count(card => card is Permanent { IsToken: true } && card.Name == source.Name));
    }

    internal static async Task CopyTrigger(TestGame game, Player you)
    {
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
            candidate => candidate.Object is TriggeredAbility);
        using var scope = game.Game.EnterScope();
        Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, entry, you, game.Services.EventBus));
    }
}
