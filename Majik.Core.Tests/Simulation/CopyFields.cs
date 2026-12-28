using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

internal static class CopyFields
{
    internal const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<Type, Func<TestGame, ZoneType, Card>> Cards = new()
    {
        [typeof(Card)] = (g, z) => g.Place(g.Alice, new Creature("Card specimen", "{1}{G}", 2, 3), z),
        [typeof(Permanent)] = (g, z) => g.Place(g.Alice, new Creature("Permanent specimen", "{1}{G}", 2, 3), z),
        [typeof(Creature)] = (g, z) => g.Place(g.Alice, new Creature("Creature specimen", "{1}{G}", 2, 3), z),
        [typeof(Planeswalker)] = (g, z) => g.Place(g.Alice, new Planeswalker("Planeswalker specimen", "{1}{U}", 4), z),
        [typeof(Battle)] = (g, z) => g.Place(g.Alice, new Battle("Battle specimen", "{2}{R}", 5), z),
        [typeof(ManifestedCreature)] = (g, _) =>
        {
            g.Place(g.Alice, "Mountain", ZoneType.Library);
            return CloakEffect.Cloak(g.Alice, g.Services.Zones)!;
        },
    };

    internal static readonly Type[] Records =
        [typeof(CastStamps), typeof(SpellStamps), typeof(CastPermissions), typeof(ExileStatus), typeof(ChoiceSlots)];

    // State a holder keeps in an object the copier writes out member by member, so a member
    // it leaves out is lost. FieldCopyComparison fails on such a type that is missing here.
    private static readonly Dictionary<Type, Func<Card, Player, object>> CopiedByHand = new()
    {
        [typeof(CounterCollection)] = (card, _) => ((Permanent)card).Counters,
        [typeof(MdfcState)] = (card, _) => card.MdfcState!,
        [typeof(TrackedObject)] = (card, _) => ((Permanent)card).LiveState.EnchantOnly!,
        [typeof(VentureState)] = (_, player) => player.Venture,
    };

    /// <summary>Made again by its one constructor, which takes all it holds. A member added
    /// beside the parameters ends that.</summary>
    internal static bool IsOnlyItsConstructor(Type type) =>
        type.GetConstructors(Declared) is [var only] && only.GetParameters().Length == type.GetFields(Declared).Length
        && type.BaseType == typeof(object);

    internal static readonly Type[] OtherHolders =
        [typeof(Player), typeof(ObjectState), typeof(PermanentState), .. Records, .. CopiedByHand.Keys];

    internal static readonly FieldInfo[] All = Cards.Keys.Concat(OtherHolders)
        .SelectMany(type => type.GetFields(Declared)).ToArray();

    internal static bool HasLibrarySpecimen(Type? type) =>
        type == typeof(Card) || type == typeof(Permanent) || type == typeof(Creature);

    internal static string MemberName(FieldInfo field) =>
        field.IsDefined(typeof(CompilerGeneratedAttribute)) && field.Name.StartsWith('<')
            ? field.Name[1..field.Name.IndexOf('>')]
            : field.Name;

    internal static string Name(FieldInfo field) => $"{field.DeclaringType!.Name}.{MemberName(field)}";

    internal static void CheckSpecimens(IEnumerable<Type> types)
    {
        foreach (var type in types)
            if (type.IsSubclassOf(typeof(Card)) && type.GetFields(Declared).Length != 0 && !Cards.ContainsKey(type))
                throw new InvalidOperationException($"{type.Name} declares fields and needs a game-copy specimen.");
    }

    internal static PropertyInfo? Reader(FieldInfo field, NotCopiedAttribute rule) =>
        rule.ReadBy is { } name ? field.DeclaringType!.GetProperty(name, Declared) : null;

    internal static readonly HashSet<string> PlacedValues =
        ["Card._zone", "Card.InstanceId", "Card.BackFaceOf", "Permanent._hasBeenOnTheBattlefield",
         "ManifestedCreature.UnderlyingCard", "PermanentState._controlHistory", "PermanentState._rareStatus", "Player.Zones",
         "TrackedObject._card", "TrackedObject._object"];

    internal static object Holder(FieldInfo field, Card card, Player player)
    {
        var type = field.DeclaringType!;
        if (type == typeof(Player)) return player;
        if (type.IsAssignableFrom(card.GetType())) return card;
        if (type == typeof(PermanentState)) return ((Permanent)card).LiveState;
        if (CopiedByHand.TryGetValue(type, out var held)) return held(card, player);
        var state = card.TurnLedger;
        return type == typeof(ObjectState) ? state
            : typeof(ObjectState).GetFields(Declared).Single(f => f.FieldType == type).GetValue(state)!;
    }

    internal static Permanent Specimen(TestGame game, FieldInfo field, ZoneType zone)
    {
        var name = Name(field);
        if (name == "Card.BackFaceOf" && zone == ZoneType.Battlefield)
        {
            var front = game.Place(game.Alice, new Creature("Front", "{1}{G}", 2, 3), ZoneType.Hand);
            var back = new Creature("Back", "{1}{G}", 3, 4);
            back.ChangeOwner(game.Alice);
            ZoneService.StandInFace(front, back);
            game.Services.Zones.MoveCard(back, ZoneType.Hand, zone, game.Alice);
            return back;
        }
        if (name == "Permanent._hasBeenOnTheBattlefield")
        {
            var returned = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Leave(returned, ZoneType.Library);
            if (zone == ZoneType.Battlefield) game.Services.Zones.MoveCard(returned, ZoneType.Library, zone, game.Alice);
            return returned;
        }
        if (name == "Permanent.SagaState")
            return (Permanent)game.Place(game.Alice, "The Huntsman's Redemption", zone);
        return (Permanent)Cards.GetValueOrDefault(field.DeclaringType!, Cards[typeof(Creature)])(game, zone);
    }

    /// <summary>Gives the specimen the object that declares <paramref name="field"/>.</summary>
    internal static void Attach(FieldInfo field, FieldPosition position)
    {
        var (type, card) = (field.DeclaringType!, position.Card);
        if (Records.Contains(type))
            typeof(ObjectState).GetFields(Declared).Single(f => f.FieldType == type)
                .SetValue(card.TurnLedger, Activator.CreateInstance(type));
        else if (type == typeof(MdfcState))
            card.MdfcState = (MdfcState)FieldValue.Registry.Make(type, position);
        else if (type == typeof(TrackedObject))
            card.LiveState.EnchantOnly = TrackedObject.Of(position.Link);
    }

    internal static void Seed(FieldInfo field, FieldPosition position, object holder)
    {
        var card = position.Card;
        var name = Name(field);
        switch (name)
        {
            case "PermanentState._controlHistory":
                position.Game.Bob.UpkeepSerial = 2;
                card.LiveState.ControlWasLostBy(position.Game.Carol, position.Game.Bob);
                return;
            case "PermanentState._rareStatus":
                card.LiveState.OrdinaryGoaders = 1U << 2;
                return;
            case "Card.BackFaceOf":
                if (card.Zone == ZoneType.Library) card.BackFaceOf = position.Link;
                return;
            case "Card._mdfcState":
                card.MdfcState = (MdfcState)FieldValue.Registry.Make(field, position);
                card.MdfcState.Transform();
                return;
            case "Card._zone":
            case "Card.InstanceId":
            case "Permanent._hasBeenOnTheBattlefield":
            case "ManifestedCreature.UnderlyingCard":
            case "Player.Zones":
            case "TrackedObject._card":
            case "TrackedObject._object":
                return;
        }

        var before = field.GetValue(holder);
        var value = FieldValue.Registry.Make(field, position, before);
        field.SetValue(holder, value);
        if (Equals(before, value) && value is not (CounterCollection or VentureState or RingState))
            throw new InvalidOperationException($"{name}: the specimen did not change.");
    }

    internal static void SeedException(FieldInfo field, FieldPosition p, object holder, NotCopiedAttribute rule)
    {
        switch (Name(field))
        {
            case "Card.ZoneChanged":
                p.Card.ZoneChanged += static (_, _) => { };
                break;
            case "Card._battlefieldRegistrations":
                p.Card.AddBattlefieldRegistration(static () => static () => { });
                break;
            case "CounterCollection.OnMutated":
                p.Card.Counters.OnMutated = static () => { };
                break;
            case "Player.SimCastingRestrictions":
                p.Game.Alice.SimCastingRestrictions = new CastingRestrictions.Store();
                break;
        }

        if (rule.Rule == CopyRule.LiveOnly && field.GetValue(holder) is null)
            throw new InvalidOperationException($"{Name(field)}: the live specimen needs a listener.");

        if (rule.Rule == CopyRule.Remade)
        {
            var reader = Reader(field, rule) ?? throw new InvalidOperationException($"{Name(field)}: invalid ReadBy.");
            var value = reader.GetValue(holder);
            if (value is null) throw new InvalidOperationException($"{Name(field)}: {rule.ReadBy} did not read a value.");
        }
    }
}
