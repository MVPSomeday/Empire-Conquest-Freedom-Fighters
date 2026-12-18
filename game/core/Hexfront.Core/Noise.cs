namespace Hexfront.Core;

/// <summary>
/// Deterministic noise built from integer hashing and plain arithmetic (no sin/cos/pow), so a seed
/// produces the same map on every machine.
/// </summary>
internal static class Noise
{
    public static uint Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)seed * 0x9E3779B1u;
            h ^= (uint)x * 0x27D4EB2Du;
            h ^= (uint)y * 0x165667B1u;
            h ^= h >> 15;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }
    }

    /// <summary>A repeatable pseudo-random number in [0, 1) for a position.</summary>
    public static double Hash01(int x, int y, int seed) => (Hash(x, y, seed) & 0xFFFFFF) / (double)0x1000000;

    public static double Value(int seed, double x, double y)
    {
        int x0 = (int)Math.Floor(x);
        int y0 = (int)Math.Floor(y);
        double fx = x - x0;
        double fy = y - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);

        double a = Hash01(x0, y0, seed);
        double b = Hash01(x0 + 1, y0, seed);
        double c = Hash01(x0, y0 + 1, seed);
        double d = Hash01(x0 + 1, y0 + 1, seed);

        double top = a + (b - a) * fx;
        double bottom = c + (d - c) * fx;
        return top + (bottom - top) * fy;
    }

    /// <summary>Fractal noise in [0, 1), averaging around 0.5.</summary>
    public static double Fbm(int seed, double x, double y, int octaves)
    {
        double sum = 0, amplitude = 1, total = 0, frequency = 1;
        for (int o = 0; o < octaves; o++)
        {
            sum += Value(seed + o * 131, x * frequency, y * frequency) * amplitude;
            total += amplitude;
            amplitude *= 0.5;
            frequency *= 2.0;
        }
        return sum / total;
    }
}
