namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>
/// The example of one record of a definition (#6085): a small class in its own file under
/// <c>Cases/</c>, found once by reflection (<see cref="DefinitionCases"/>), so a pull request that adds a record
/// adds a file and edits no list another one edits. The case holds what the tests of
/// <c>DefinitionRecordsTests</c> need to know about the record: a value to make, equal to the next one made, and,
/// where the record has them, values it must differ from and constructions it must refuse.
/// <para>Derive from <see cref="RecordCase{T}"/>, not from this class. The record a case is for is the type of what it makes.</para>
/// </summary>
internal abstract class RecordCase
{
    /// <summary>A new value on each call, equal to every other one (the same one for <see cref="OneInstance"/>).</summary>
    internal abstract object Example();

    /// <summary>The record has exactly one instance (a singleton, or a class compared by reference), so two examples are the same
    /// object. Say why in a comment.</summary>
    internal virtual bool OneInstance => false;

    /// <summary>Values of the same record that must not equal <see cref="Example"/>: one thing in them differs.</summary>
    internal virtual IEnumerable<object> Different() => [];

    /// <summary>Constructions that must throw <see cref="ArgumentException"/>. Use <see cref="Refuse"/> with
    /// a direct constructor or factory call so the same arguments can also run through the schema.</summary>
    internal virtual IEnumerable<RefusedDefinition> Refused() => [];

    protected static RefusedDefinition Refuse(System.Linq.Expressions.Expression<Func<object>> construction) => new(construction);
}

/// <summary>A <see cref="RecordCase"/> that makes a <typeparamref name="T"/>. When <typeparamref name="T"/> is a concrete type it is
/// the record the case is for, and the registry fails a case that makes another type. A record a test cannot name (a private one)
/// is made through its base: <c>RecordCase&lt;FrameDef&gt;</c>.</summary>
internal abstract class RecordCase<T> : RecordCase where T : class
{
    protected abstract T Make();

    internal sealed override object Example() => Make();
}
