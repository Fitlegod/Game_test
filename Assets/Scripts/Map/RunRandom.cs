using System;
using System.Text;

public static class RunRandom
{
    public static Random Create(string seed, string stream) => new Random(Hash(seed + ":" + stream));

    public static Random ForRoom(string seed, int roomId, string stream) =>
        Create(seed, FormattableString.Invariant($"room:{roomId}:{stream}"));

    // FNV-1a: в отличие от string.GetHashCode, результат сохраняется между запусками.
    private static int Hash(string value)
    {
        uint hash = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(value))
            hash = unchecked((hash ^ b) * 16777619);
        return unchecked((int)hash);
    }
}
