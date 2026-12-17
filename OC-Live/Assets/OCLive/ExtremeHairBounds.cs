using System;
using UnityEngine;

namespace OCLive
{
    // Small bind-space boxes for each weighted bone of both hair meshes.
    public sealed class ExtremeHairBounds : ScriptableObject
    {
        [Serializable]
        public struct Cluster
        {
            public string bone;
            public Bounds[] boxes;
        }
        public Cluster[] clusters;
        public const string Key = "ExtremeHairBounds";
        public static bool IsHair(string name)
        {
            return name.StartsWith("02 • 短发",StringComparison.Ordinal) ||
                   name.StartsWith("EcoLocks",StringComparison.Ordinal);
        }
    }
}
