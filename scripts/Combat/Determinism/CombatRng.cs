namespace MoeChess.Combat.Determinism
{
    public static class CombatRng
    {
        public static ulong Seed { get; set; } = 1337UL;

        public static void Init(ulong seed)
        {
            Seed = seed != 0 ? seed : 1337UL;
        }

        public static ulong Hash(ulong seed, ulong stream, ulong domain, ulong sequence)
        {
            ulong z = seed + (stream * 0x9E3779B97F4A7C15UL) + (domain * 0xBF58476D1CE4E5B9UL) + sequence;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public static float Randf(ulong stream, ulong domain, ulong sequence)
        {
            ulong h = Hash(Seed, stream, domain, sequence);
            return (float)((h >> 40) / 16777216.0); // 24-bit float in [0, 1)
        }

        public static int RandRange(ulong stream, ulong domain, ulong sequence, int min, int max)
        {
            if (max <= min) return min;
            ulong h = Hash(Seed, stream, domain, sequence);
            return min + (int)(h % (ulong)(max - min));
        }

        public static float RandRange(ulong stream, ulong domain, ulong sequence, float min, float max)
        {
            return min + Randf(stream, domain, sequence) * (max - min);
        }
    }
}
