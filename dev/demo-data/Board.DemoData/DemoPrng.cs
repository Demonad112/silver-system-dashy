namespace Board.DemoData;

/// <summary>SplitMix64 (same algorithm as tools/CorpusGen): identical output on every platform.</summary>
internal sealed class DemoPrng(long seed)
{
    private ulong state = unchecked((ulong)seed);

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

    public int Next(int exclusiveMax) => (int)(NextULong() % (ulong)exclusiveMax);

    public T Pick<T>(IReadOnlyList<T> items) => items[Next(items.Count)];
}
