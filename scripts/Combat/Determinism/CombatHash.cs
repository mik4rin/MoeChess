using System.Collections.Generic;
using Godot;

namespace MoeChess.Combat.Determinism
{
    public static class CombatHash
    {
        private const ulong FnvOffsetBasis = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        private static readonly System.Comparison<UnitBase> _idComparison = (a, b) =>
        {
            int idA = a != null ? a.NetworkInstanceId : 0;
            int idB = b != null ? b.NetworkInstanceId : 0;
            return idA.CompareTo(idB);
        };

        public static ulong Compute(long tick, List<UnitBase> units)
        {
            ulong hash = FnvOffsetBasis;
            hash ^= (ulong)tick;
            hash *= FnvPrime;

            if (units == null || units.Count == 0) return hash;

            // Sort units deterministically by NetworkInstanceId for stable hash order
            units.Sort(_idComparison);

            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || !GodotObject.IsInstanceValid(u) || u.IsDead || u.CurrentState != UnitState.OnField) continue;

                int id = u.NetworkInstanceId;
                int hp = u.Stats != null ? u.Stats.health_current : 0;
                int mana = u.Stats != null ? u.Stats.mana_current : 0;
                int hexX = u.HexCoord.X;
                int hexY = u.HexCoord.Y;
                int state = (int)u.CurrentState;

                hash ^= (ulong)id;
                hash *= FnvPrime;
                hash ^= (ulong)(uint)hp;
                hash *= FnvPrime;
                hash ^= (ulong)(uint)mana;
                hash *= FnvPrime;
                hash ^= (ulong)(uint)((hexX << 16) | (hexY & 0xFFFF));
                hash *= FnvPrime;
                hash ^= (ulong)(uint)state;
                hash *= FnvPrime;
            }

            return hash;
        }
    }
}
