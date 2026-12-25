namespace WargameTutor.Rules;

/// <summary>Source of D6 results, so lessons can script the dice and free play can randomise them.</summary>
public interface IDice
{
    int RollD6();
}

/// <summary>Seeded random dice: the same seed always produces the same sequence.</summary>
public sealed class RandomDice(int seed) : IDice
{
    private readonly Random _random = new(seed);

    public int RollD6() => _random.Next(1, 7);
}

/// <summary>
/// Plays back a fixed sequence. Running out throws rather than falling back to random dice, because a
/// lesson that silently goes off-script would teach the wrong thing.
/// </summary>
public sealed class ScriptedDice : IDice
{
    private readonly Queue<int> _values;

    public ScriptedDice(params IEnumerable<int> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = new Queue<int>(values);

        foreach (var value in _values)
        {
            if (value is < 1 or > 6)
                throw new ArgumentOutOfRangeException(
                    nameof(values),
                    value,
                    "Scripted dice must be between 1 and 6."
                );
        }
    }

    public int Remaining => _values.Count;

    public int RollD6() =>
        _values.TryDequeue(out var value)
            ? value
            : throw new InvalidOperationException("The scripted dice have run out.");
}
