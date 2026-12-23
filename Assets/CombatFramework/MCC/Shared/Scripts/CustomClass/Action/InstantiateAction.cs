using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    public class InstantiateAction : Action
    {
        public string path; // The path of the prefab to instantiate from Resources folder.
        public bool asChild; // Whether load the prefab as the child transform
        public Entity entity(GraphRuntimeState _runtime)
        {
            return GetEntity(inputPort[1].connectedNodes[0], _runtime);
        }
        public bool setPos;
        public float posX;
        public float posY;
        public float posZ;
        public bool setAngle;
        public float angleX;
        public float angleY;
        public float angleZ;
        public bool setScale;
        public float scale_multiplier(GraphRuntimeState _runtime)
        {
            return GetVariableValue(inputPort[2].connectedNodes[0], _runtime);
        }
        public bool set_active;
        public bool send_msg;
        public string msg;

        public InstantiateAction() { }

        public InstantiateAction(Action _baseClass) : base(_baseClass) { }

        public InstantiateAction InitAction(Action _baseClass)
        {
            InstantiateAction _newObj = new InstantiateAction(_baseClass);
            _newObj.path = _baseClass.StringValues[0];
            _newObj.asChild = _baseClass.BoolValues[0];
            _newObj.setPos = _baseClass.BoolValues[1];
            _newObj.posX = _baseClass.FloatValues[0];
            _newObj.posY = _baseClass.FloatValues[1];
            _newObj.posZ = _baseClass.FloatValues[2];
            _newObj.setAngle = _baseClass.BoolValues[2];
            _newObj.angleX = _baseClass.FloatValues[3];
            _newObj.angleY = _baseClass.FloatValues[4];
            _newObj.angleZ = _baseClass.FloatValues[5];
            _newObj.setScale = _baseClass.BoolValues[3];
            _newObj.set_active = _baseClass.BoolValues[4];
            _newObj.send_msg = _baseClass.BoolValues[5];
            _newObj.msg = _baseClass.StringValues[1];
            return _newObj;
        }

        public override void Execute(GraphRuntimeState _runtime)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            double startedAt = CombatClock.Now();
            float scaleMul = setScale ? scale_multiplier(_runtime) : 1f;
            string effectivePath = prefabBinding != null && !string.IsNullOrWhiteSpace(prefabBinding.path)
                ? prefabBinding.path
                : path;

            var loader = SGD_Settings.Instance.CustomLoader;
            if (loader && loader is not NsLibSkillAssetLoader)
            {
#pragma warning disable CS0618
                var customPrefab = AssetLoader.instance.LoadResource<GameObject>(effectivePath);
#pragma warning restore CS0618
                if (!customPrefab)
                {
                    if (SGD_Settings.Instance.DebugLevel >= 1) Debug.LogError($"InstantiateAction {Uid} 找不到表现 Prefab：{effectivePath}");
                    return;
                }
                SpawnLegacy(_runtime, customPrefab, startedAt, scaleMul);
                return;
            }

            if (!SkillResourceAddresses.TryGetFileName(effectivePath, out string address))
            {
                if (SGD_Settings.Instance.DebugLevel >= 1)
                    Debug.LogError($"InstantiateAction {Uid} 找不到有效的表现 Prefab 地址：{effectivePath}");
                return;
            }

            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, _runtime))
                    SpawnOwned(actor, address, startedAt, scaleMul, _runtime);
                return;
            }

            var bound = asChild ? SkillPlayback.ReadEntity(this, 1, _runtime) : null;
            var parentActor = bound != null ? GameManager.FindEntityInstance(bound) : null;
            if (asChild && !parentActor) return;
            SpawnOwned(parentActor, address, startedAt, scaleMul, _runtime);
        }

        private void SpawnOwned(EntityComponent parentActor, string address, double startedAt, float scaleMul, GraphRuntimeState runtime)
        {
            Vector3? slotScale = setScale ? Vector3.one * Mathf.Max(0.01f, scaleMul) : (Vector3?)null;
            if (parentActor)
            {
                SkillOwnedPrefabSlot.Create(
                    parentActor.ResourceLoader,
                    parentActor.transform,
                    "Instantiate_" + Uid,
                    address,
                    startedAt,
                    timed: false,
                    applyCatchUp: true,
                    scale: slotScale,
                    onSpawned: spawned => ConfigureSpawned(spawned, hasParent: true, scaleMul, applyLocalScale: false),
                    activateOnSpawn: false);
                return;
            }

            var targetScene = runtime.RootState.RootInstance ? runtime.RootState.RootInstance.scene : SceneManager.GetActiveScene();
            SkillOwnedPrefabSlot.CreateStandalone(
                targetScene,
                "Instantiate_" + Uid,
                address,
                startedAt,
                onSpawned: spawned => ConfigureSpawned(spawned, hasParent: false, scaleMul, applyLocalScale: false),
                activateOnSpawn: false,
                scale: slotScale);
        }

        private void SpawnLegacy(GraphRuntimeState _runtime, GameObject prefab, double startedAt, float scaleMul)
        {
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, _runtime))
                    SpawnDirect(prefab, actor.transform, startedAt, scaleMul);
                return;
            }

            var bound = asChild ? SkillPlayback.ReadEntity(this, 1, _runtime) : null;
            var parentActor = bound != null ? GameManager.GetEntityInstance(bound.uid) : null;
            if (!asChild || parentActor)
                SpawnDirect(prefab, parentActor ? parentActor.transform : null, startedAt, scaleMul);
        }

        private void SpawnDirect(GameObject prefab, Transform parent, double startedAt, float scaleMul)
        {
            var _newObj = Object.Instantiate(prefab, parent);
            Vector3 authoredRoot = _newObj.transform.localScale;
            SkillEffectPlaybackTime.Bind(_newObj, startedAt);
            SkillPlayback.EnsureResourceLoader(_newObj);
            SkillPlayback.TrackTemporaryObject(_newObj);
            float effectiveMul = setScale ? Mathf.Max(0.01f, scaleMul) : 1f;
            ConfigureSpawned(_newObj, parent != null, effectiveMul, applyLocalScale: true);
            if (setScale)
                SkillEffectScale.Apply(_newObj, Vector3.one * effectiveMul, scaleAppliedOnRootInstance: true, authoredRoot);
        }

        private void ConfigureSpawned(GameObject _newObj, bool hasParent, float scaleMul, bool applyLocalScale = true)
        {
            if (hasParent)
            {
                if (setPos)
                {
                    if (!applyLocalScale && _newObj.transform.parent)
                        _newObj.transform.parent.localPosition = new Vector3(posX, posY, posZ);
                    else
                        _newObj.transform.localPosition = new Vector3(posX, posY, posZ);
                }
            }
            else if (setPos)
            {
                if (_newObj.transform.parent)
                    _newObj.transform.parent.position = new Vector3(posX, posY, posZ);
                else
                    _newObj.transform.position = new Vector3(posX, posY, posZ);
            }

            if (setAngle) _newObj.transform.localEulerAngles = new Vector3(angleX, angleY, angleZ);
            if (setScale && applyLocalScale) _newObj.transform.localScale *= scaleMul;
            if (set_active) _newObj.SetActive(true);
            if (send_msg && !string.IsNullOrEmpty(msg)) _newObj.SendMessage(msg, SendMessageOptions.DontRequireReceiver);
        }
    }
}
