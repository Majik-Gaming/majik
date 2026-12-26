namespace Majik.Core.Rules.Sba;

/// <summary>One rule in the read-only discovery phase of a state-based action pass (CR 704.3).</summary>
public interface IStateBasedActionCheck
{
    string Name { get; }
    void Find(SbaContext context);
}
