using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    // Only instantiated in isolated tests to exercise serialized references to raw data.
    public sealed class ABSpecialFoldersReference : ScriptableObject
    {
        public Object data;
    }
}
