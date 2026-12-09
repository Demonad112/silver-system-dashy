namespace CorpusGen;

/// <summary>SplitMix64: tiny, fully specified, identical on every platform and runtime version.</summary>
public sealed class Prng
{
    private ulong state;

    public Prng(long seed) => state = unchecked((ulong)seed);

    public ulong NextULong()
    {
        unchecked
        {
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Uniform in [0, exclusiveMax).</summary>
    public int Next(int exclusiveMax) => (int)(NextULong() % (ulong)exclusiveMax);

    /// <summary>Uniform in [min, exclusiveMax).</summary>
    public int Next(int min, int exclusiveMax) => min + Next(exclusiveMax - min);

    public T Pick<T>(IReadOnlyList<T> items) => items[Next(items.Count)];
}
