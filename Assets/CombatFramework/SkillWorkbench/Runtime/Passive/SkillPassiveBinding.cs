using System;

namespace SoftKitty
{
    [Serializable]
    public sealed class SkillPassiveBinding : SkillAssetBinding
    {
        public SkillPassiveBinding Copy() => new SkillPassiveBinding { path = path, guid = guid };
        public PassiveSkillGraph LoadGraph(out bool shouldRelease) => Load<PassiveSkillGraph>(out shouldRelease);
    }
}
