using UnityEngine;
using System.Collections;
using System.Collections.Generic;

namespace SoftKitty
{
    /// <summary>
    /// CombatDamage inherits from GraphInstance and adds specific functionality for handling damage detection and dealing damage in combat scenarios.
    /// You can take this as an example create your own script inherits from GraphInstance, using GraphObject to achieve unique function.
    /// </summary>
    public class CombatDamage : GraphInstance
    {
        #region Variables
        public List<DynamicFloat> DynamicFloatList = new List<DynamicFloat>();
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("TargetEntity")]
        private EntityComponent authoredTarget;
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("DealerEntity")]
        private EntityComponent authoredDealer;
        private SkillEntityHandle targetBinding, dealerBinding;

        public EntityComponent TargetEntity
        {
            get => ReadBinding(ref authoredTarget, ref targetBinding);
            set => SetBinding(value, ref authoredTarget, ref targetBinding);
        }
        public EntityComponent DealerEntity
        {
            get => ReadBinding(ref authoredDealer, ref dealerBinding);
            set => SetBinding(value, ref authoredDealer, ref dealerBinding);
        }

        // Unity deserializes scene links before Awake. Consume each authored link once per runtime instance.
        private static EntityComponent ReadBinding(ref EntityComponent authored, ref SkillEntityHandle binding)
        {
            if (!Application.isPlaying) return authored;
            if (!authored) return binding.Actor;
            var actor = authored;
            SetBinding(actor, ref authored, ref binding);
            return actor;
        }

        private static void SetBinding(EntityComponent actor, ref EntityComponent authored, ref SkillEntityHandle binding)
        {
            if (Application.isPlaying)
            {
                binding = new SkillEntityHandle(actor);
                authored = null;
            }
            else authored = actor;
        }

        public override void Awake()
        {
            base.Awake();
            if (ProjectileMode != ProjectileModes.Disable) SkillPlayback.EnsureResourceLoader(gameObject);
            if (authoredTarget) SetBinding(authoredTarget, ref authoredTarget, ref targetBinding);
            if (authoredDealer) SetBinding(authoredDealer, ref authoredDealer, ref dealerBinding);
        }
        public bool Enable = true;
        public float DamageCoolDown = 0.2F;
        public bool PhysicsDetection = false;
        public enum PhysicsTypes
        {
            Trigger_Collider,
            Rigidbody_Collider,
            Raycast,
            SphereCast,
            Overlap_Sphere,
            Overlap_Capsule
        }
        public bool is2D = false;
        public float min2dDepth = -1F;
        public float max2dDepth = 1F;
        public PhysicsTypes PhysicsType;
        public int PhysicsInterval = 1;
        public LayerMask PhysicsLayerMask;
        public List<Collider> mColliders = new List<Collider>();
        public List<Collider2D> mColliders2D = new List<Collider2D>();
        public Rigidbody mRigid;
        public Rigidbody2D mRigid2D;
        public List<string> TagFilter = new List<string>();
        public float Distance=1F;
        public float Radius=0.2F;
        public Vector3 DirOffset = new Vector3(0F, 0F, 1F);
        public Vector3 PosOffset = new Vector3(0F, 0F, 0.5F);
        public bool IgnoreTriggerColliders = false;
        public bool PhysicsPreview = true;
        public enum ProjectileModes
        {
            Disable,
            ScriptDrive,
            PhysicsDrive
        }
        public ProjectileModes ProjectileMode;
        public float ProjectileGravity = 1F;
        public bool ProjectileUseGravity = true;
        public float ProjectileSpeed = 40F;
        public float ProjectileLife = 8F;
        public bool DestroyOnHitGround = true;
        public bool DestroyOnHitTarget = true;
        public SkillPrefabBinding ExhaustedPrefabBinding;
        public float ExhaustedDuration;
        public SkillPrefabBinding HitGroundEffectPrefabBinding;
        public float HitGroundDuration;
        public SkillPrefabBinding HitTargetEffectPrefabBinding;
        public float HitTargetDuration;
        public bool AutoSeekingTarget=false;
        public float SeekingRadius = 20F;
        public float SeekingAngularVelocity = 150F;
        public bool LaunchOnStart = true;
        public AnimationCurve ProjectileSpeedCurve=new AnimationCurve();
        #endregion

        #region Internal Methods
        [HideInInspector]
        public bool ui_optionalRef = false;
        [HideInInspector]
        public bool ui_physics = false;
        [HideInInspector]
        public bool ui_projectile = false;
        private Coroutine AutoDisableCo;
        private ulong autoDisableTimerId;
        private Dictionary<ulong, float> DamagedEntities = new Dictionary<ulong, float>();
        private List<ulong> PendingRemoveEntities = new List<ulong>();
        private List<ulong> DamagedEntitiesKeys = new List<ulong>();
        private Entity instanceEntity;
        private bool projectileLaunched = false;
        private SkillAttributeSnapshot projectileAttributes;

        private Entity ProjectileDealer()
        {
            var bound = mRuntime.RootState.InvolvedEntityDic != null ? GetDealerEntity() : null;
            if (bound != null || mRuntime.RootState.HasEntityBinding("Dealer")) return bound;
            var actor = DealerEntity ? DealerEntity : GetComponentInParent<EntityComponent>();
            return actor ? actor.mData : null;
        }
        private SkillEntityHandle seeking;
        private EntityComponent seekingTarget
        {
            get => seeking.Actor;
            set => seeking = new SkillEntityHandle(value);
        }
        private float life = 0F;

        private ContactFilter2D groundFilter = new ContactFilter2D();
        private ContactFilter2D filter = new ContactFilter2D();
        private RaycastHit2D[] _hits = new RaycastHit2D[1];
        private RaycastHit2D[] _groundHits = new RaycastHit2D[1];
        private Collider2D[] _cols = new Collider2D[10];
        private int _hitCount = 0;
        private RaycastHit hit;
        private RaycastHit groundHit;
        private Collider[] _3dCols = new Collider[10];

        private int _seekCount = 0;
        private Collider2D[] _seekCols = new Collider2D[5];
        private Vector3 projectileDir;

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (Application.isPlaying) return;
            if (ProjectileMode!= ProjectileModes.Disable) {
                Color _oriColor = Gizmos.color;
                Gizmos.color = Color.yellow;
                if (is2D)
                {
                    Gizmos.DrawLine(transform.position, transform.position + transform.right * 3F);
                    Gizmos.DrawLine(transform.position + transform.right * 3F, transform.position + transform.right * 2F + transform.up * 1F);
                    Gizmos.DrawLine(transform.position + transform.right * 3F, transform.position + transform.right * 2F - transform.up * 1F);
                }
                else
                {
                    Gizmos.DrawLine(transform.position, transform.position + transform.forward * 3F);
                    Gizmos.DrawLine(transform.position + transform.forward * 3F, transform.position + transform.forward * 2F + transform.up * 1F);
                    Gizmos.DrawLine(transform.position + transform.forward * 3F, transform.position + transform.forward * 2F - transform.up * 1F);
                }
                Gizmos.color = _oriColor;
            }
            if (PhysicsDetection && PhysicsPreview && PhysicsType != PhysicsTypes.Trigger_Collider && PhysicsType != PhysicsTypes.Rigidbody_Collider)
            {
                Color _oriColor = Gizmos.color;
                Gizmos.color = Color.green;
                switch (PhysicsType) {
                    case PhysicsTypes.Raycast:
                        Gizmos.DrawLine(GetPhysicsPos(), GetPhysicsPos() + GetPhysicsDir() * Distance);
                        break;
                    case PhysicsTypes.SphereCast:
                        Gizmos.DrawWireSphere(GetPhysicsPos(), Radius);
                        Gizmos.DrawLine(GetPhysicsPos()-transform.right* Radius, GetPhysicsPos() + GetPhysicsDir() * Distance - transform.right * Radius);
                        Gizmos.DrawLine(GetPhysicsPos() + transform.right * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance + transform.right * Radius);
                        Gizmos.DrawLine(GetPhysicsPos() - transform.up * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance - transform.up * Radius);
                        Gizmos.DrawLine(GetPhysicsPos() + transform.up * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance + transform.up * Radius);
                        Gizmos.DrawWireSphere(GetPhysicsPos() + GetPhysicsDir() * Distance, Radius);
                        break;
                    case PhysicsTypes.Overlap_Capsule:
                        Gizmos.DrawWireSphere(GetPhysicsPos(), Radius);
                        Gizmos.DrawLine(GetPhysicsPos() - transform.right * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance - transform.right * Radius);
                        Gizmos.DrawLine(GetPhysicsPos() + transform.right * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance + transform.right * Radius);
                        Gizmos.DrawLine(GetPhysicsPos() - transform.up * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance - transform.up * Radius);
                        Gizmos.DrawLine(GetPhysicsPos() + transform.up * Radius, GetPhysicsPos() + GetPhysicsDir() * Distance + transform.up * Radius);
                        Gizmos.DrawWireSphere(GetPhysicsPos() + GetPhysicsDir() * Distance, Radius);
                        break;
                    case PhysicsTypes.Overlap_Sphere:
                        Gizmos.DrawWireSphere(GetPhysicsPos(), Radius);
                        break;
                }
                Gizmos.color = _oriColor;
            }
        }
#endif
        IEnumerator AutoDisableLater(float _time)
        {
            yield return new WaitForSeconds(_time);
            SetEnable(false);
        }
        
        private void VerifyObject(GameObject obj)
        {
            EntityComponent _entity = GetTarget(obj);
            if (_entity!=null){
                if (DamageCoolDown > 0F && DamagedEntities.ContainsKey(_entity.mData.RuntimeId)) return;
                if (DamageCoolDown > 0F) DamagedEntities.Add(_entity.mData.RuntimeId, DamageCoolDown);
                DealDamage(_entity.mData);
            }
        }

        private EntityComponent GetTarget(GameObject obj)
        {
            EntityComponent _entity = null;
            if (obj.GetComponent<EntityComponent>())
                _entity = obj.GetComponent<EntityComponent>();
            else if (obj.GetComponentInChildren<EntityComponent>())
                _entity = obj.GetComponentInChildren<EntityComponent>();
            else if (obj.GetComponentInParent<EntityComponent>())
                _entity = obj.GetComponentInParent<EntityComponent>();

            if (_entity != null && _entity.mData != null && _entity.hasMatchingTag(TagFilter)) return _entity;
            return null;
        }

        private Vector3 GetPhysicsPos()
        {
            return transform.position + transform.rotation * PosOffset;
        }
        private Vector3 GetPhysicsDir()
        {
            return (transform.rotation * DirOffset).normalized;
        }
        private Vector2 GetPhysics2dPos()
        {
            return new Vector2(GetPhysicsPos().x, GetPhysicsPos().y);
        }
        private Vector2 GetPhysics2dDir()
        {
            return new Vector2(GetPhysicsDir().x, GetPhysicsDir().y);
        }
        public void UpdateInstanceEntity()
        {
            instanceEntity.Position = transform.position;
            instanceEntity.Forward = transform.forward;
            instanceEntity.Scale = transform.localScale;
        }

        public override void Init()
        {
            base.Init();
            if (currentRootInstance != null)
            {
                mRuntime.RootState.RootInstance = gameObject;
                foreach (var obj in currentRootInstance.Handlers) obj.Init();
                foreach (var obj in currentRootInstance.ConditionGroups) obj.Init();
                instanceEntity = new Entity();
                instanceEntity.uid = "instance";
                mRuntime.RootState.SetInvolvedEntity("Instance", instanceEntity);
                if (projectileAttributes != null)
                {
                    mRuntime.CasterSnapshot = projectileAttributes;
                    mRuntime.RootState.SetInvolvedEntity("Dealer", GameManager.GetEntityByRuntimeId(projectileAttributes.DealerId));
                }
                inited = true;
            }
        }

        #endregion

        #region MonoBehaviour
        public override void Start()
        {
            base.Start();
            SetEnable(Enable);
            if (ProjectileMode!= ProjectileModes.Disable && LaunchOnStart) Launch();
        }

        public virtual void OnEnable()
        {
            // A freshly instantiated prefab can receive its owner before Start.
            if (ProjectileMode != ProjectileModes.Disable && LaunchOnStart && ProjectileDealer() != null) Launch();
        }
        public virtual void Update()
        {
            if (DamageCoolDown > 0F)
            {
                PendingRemoveEntities.Clear();
                DamagedEntitiesKeys.Clear();
                DamagedEntitiesKeys.AddRange(DamagedEntities.Keys);
                foreach (var _key in DamagedEntitiesKeys)
                {
                    DamagedEntities[_key] = Mathf.MoveTowards(DamagedEntities[_key], 0F, Time.deltaTime);
                    if (DamagedEntities[_key] <= 0F) PendingRemoveEntities.Add(_key);
                }
                foreach (var _key in PendingRemoveEntities)
                {
                    if (DamagedEntities.ContainsKey(_key)) DamagedEntities.Remove(_key);
                }
                DamagedEntitiesKeys.Clear();
                PendingRemoveEntities.Clear();
            }
        }
        public virtual void FixedUpdate()
        {
            if (is2D)
            {
                Physics2DCast();
            }
            else
            {
                PhysicsCast();
            }
            if (projectileLaunched && ProjectileMode != ProjectileModes.Disable)
            {
                life += Time.fixedDeltaTime;

                if (AutoSeekingTarget)
                {
                    if (seekingTarget == null)
                    {
                        if (is2D)
                        {
                            filter.useTriggers = !IgnoreTriggerColliders;
                            filter.minDepth = min2dDepth;
                            filter.maxDepth = max2dDepth;
                            filter.layerMask = PhysicsLayerMask;
                            filter.useLayerMask = true;
                            filter.useDepth = true;
                            filter.useTriggers = true;

                            _seekCount = Physics2D.OverlapCircle(transform.position, SeekingRadius, filter, _seekCols);
                            for (int i=0;i< _seekCount;i++){
                                if (i < _seekCols.Length && _seekCols[i]!=null) {
                                    EntityComponent _target = GetTarget(_seekCols[i].gameObject);
                                    if (_target != null)
                                    {
                                        if (seekingTarget != null)
                                        {
                                            if (Vector3.Angle(transform.right, (_target.Position - transform.position).normalized) < Vector3.Angle(transform.right, (seekingTarget.Position - transform.position).normalized))
                                            {
                                                seekingTarget = _target;
                                            }
                                        }
                                        else
                                        {
                                            seekingTarget = _target;
                                        }
                                    }
                                }
                            }
                            System.Array.Clear(_seekCols, 0, _seekCount);
                        }
                        else
                        {
                            var candidates = Physics.OverlapSphere(transform.position, SeekingRadius, PhysicsLayerMask, IgnoreTriggerColliders ? QueryTriggerInteraction.Ignore : QueryTriggerInteraction.Collide);
                            foreach (var obj in candidates)
                            {
                                EntityComponent _target = GetTarget(obj.gameObject);
                                if (_target != null)
                                {
                                    if (seekingTarget != null)
                                    {
                                        if (Vector3.Angle(transform.forward, (_target.Position - transform.position).normalized) < Vector3.Angle(transform.forward, (seekingTarget.Position - transform.position).normalized))
                                        {
                                            seekingTarget = _target;
                                        }
                                    }
                                    else
                                    {
                                        seekingTarget = _target;
                                    }
                                }
                            }
                        }

                        
                    }
                    else
                    {
                        projectileDir = (seekingTarget.Position + Vector3.up * 0.5F - transform.position).normalized;
                        if (is2D) projectileDir.z = 0F;
                        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(projectileDir), SeekingAngularVelocity*Time.fixedDeltaTime);
                    }
                }

                if (life >= ProjectileLife)
                {
                    SpawnProjectileEffect(ExhaustedPrefabBinding, ExhaustedDuration, transform.position);
                    Destroy(gameObject);
                }
                else if (ProjectileMode == ProjectileModes.ScriptDrive)
                {
                    
                    if (is2D)
                    {
                        projectileDir = transform.right;
                        projectileDir.z = 0F;
                    }
                    else
                    {
                        projectileDir = transform.forward;
                    }
                    transform.position += projectileDir * Mathf.Max(1F, ProjectileSpeed * ProjectileSpeedCurve.Evaluate(Mathf.Clamp01(life/ProjectileLife)))*Time.fixedDeltaTime;
                    projectileDir += Vector3.down * ProjectileGravity * 0.1F * Time.fixedDeltaTime;
                    if (is2D)
                    {
                        projectileDir.z = 0F;
                        transform.right = projectileDir.normalized;
                    }
                    else
                    {
                        transform.forward = projectileDir.normalized;
                    }
                }
                if (DestroyOnHitGround || HasHitGroundEffect)
                {
                    if (is2D)
                    {
                        groundFilter.useTriggers = false;
                        groundFilter.minDepth = -0.1F;
                        groundFilter.maxDepth = 0.1F;
                        groundFilter.layerMask = SGD_Settings.Instance.GroundLayer;
                        groundFilter.useLayerMask = true;
                        groundFilter.useDepth = true;
                        groundFilter.useTriggers = true;
                        if (Physics2D.CircleCast(transform.position,0.1F, transform.right, groundFilter, _groundHits, 1F) > 0)
                        {
                            CheckingGround(_groundHits[0].collider.gameObject, groundHit.point);
                        }
                    }
                    else
                    {
                        if (Physics.SphereCast(transform.position, 0.1F, transform.forward, out groundHit, 1F, SGD_Settings.Instance.GroundLayer, QueryTriggerInteraction.Ignore))
                        {
                            CheckingGround(groundHit.collider.gameObject, groundHit.point);
                        }
                    }
                }
            }
        }

        private bool HasHitGroundEffect => HitGroundEffectPrefabBinding != null && HitGroundEffectPrefabBinding.HasValue;

        private void CheckingGround(GameObject _obj, Vector3 _point)
        {
            if ((SGD_Settings.Instance.GroundLayer & (1 << _obj.layer)) != 0)
            {
                SpawnProjectileEffect(HitGroundEffectPrefabBinding, HitGroundDuration, _point);
                if (DestroyOnHitGround) Destroy(gameObject, Mathf.Clamp(DamageCoolDown * 0.8F, Time.fixedDeltaTime * 2F, 0.3F));
            }
        }

        public virtual void OnCollisionEnter(Collision collision)
        {
            if (is2D) return;
            if (projectileLaunched && ProjectileMode != ProjectileModes.Disable && (DestroyOnHitGround || HasHitGroundEffect)) CheckingGround(collision.collider.gameObject, collision.contacts[0].point);
            if (!PhysicsDetection || PhysicsType != PhysicsTypes.Rigidbody_Collider || !Enable) return;
            if (collision.collider != null && (!collision.collider.isTrigger || !IgnoreTriggerColliders) && (PhysicsLayerMask & (1 << collision.collider.gameObject.layer)) != 0) VerifyObject(collision.collider.gameObject);
        }

        public virtual void OnTriggerEnter(Collider other)
        {
            if (is2D) return;
            if (projectileLaunched && ProjectileMode != ProjectileModes.Disable && (DestroyOnHitGround || HasHitGroundEffect)) CheckingGround(other.gameObject, transform.position);
            if (!PhysicsDetection || PhysicsType != PhysicsTypes.Trigger_Collider || !Enable) return;
            if ((!other.isTrigger || !IgnoreTriggerColliders) && (PhysicsLayerMask & (1 << other.gameObject.layer)) != 0) VerifyObject(other.gameObject);
           
        }

        public virtual void OnCollisionEnter2D(Collision2D collision)
        {
            if (!is2D) return;
            if (projectileLaunched && ProjectileMode != ProjectileModes.Disable && (DestroyOnHitGround || HasHitGroundEffect)) CheckingGround(collision.collider.gameObject, collision.contacts[0].point);
            if (!PhysicsDetection || PhysicsType != PhysicsTypes.Rigidbody_Collider || !Enable) return;
            if (collision.collider != null && (!collision.collider.isTrigger || !IgnoreTriggerColliders) && (PhysicsLayerMask & (1 << collision.collider.gameObject.layer)) != 0) VerifyObject(collision.collider.gameObject);
        }

        public void OnTriggerEnter2D(Collider2D other)
        {
            if (!is2D) return;
            if (projectileLaunched && ProjectileMode != ProjectileModes.Disable && (DestroyOnHitGround || HasHitGroundEffect)) CheckingGround(other.gameObject, transform.position);
            if (!PhysicsDetection || PhysicsType != PhysicsTypes.Trigger_Collider || !Enable) return;
            if ((!other.isTrigger || !IgnoreTriggerColliders) && (PhysicsLayerMask & (1 << other.gameObject.layer)) != 0) VerifyObject(other.gameObject);
        }

        #endregion

        #region Methods
        /// <summary>
        /// Enables or disables damage detection.
        /// </summary>
        /// <param name="_eanble"></param>
        public void SetEnable(bool _eanble)
        {
            Enable = _eanble;
            foreach (var obj in mColliders)
            {
                if(obj) obj.enabled = Enable;
            }
            foreach (var obj in mColliders2D)
            {
                if (obj) obj.enabled = Enable;
            }
            if (mRigid) mRigid.isKinematic = (PhysicsType == PhysicsTypes.Trigger_Collider || !Enable);
            if (mRigid2D) mRigid2D.bodyType = (PhysicsType == PhysicsTypes.Trigger_Collider || !Enable)? RigidbodyType2D.Kinematic: RigidbodyType2D.Dynamic;
            if (Enable) {
                if (is2D)
                {
                    Physics2DCast();
                }
                else
                {
                    PhysicsCast();
                }
            }
        }
        /// <summary>
        /// Enables damage detection and automatically disables it after a specified number of seconds.
        /// </summary>
        /// <param name="_autoDisableAfterSeconds"></param>
        public void SetEnable(float _autoDisableAfterSeconds)
        {
            SetEnable(true);
            if (AutoDisableCo != null)
            {
                StopCoroutine(AutoDisableCo);
                AutoDisableCo = null;
            }
            if (autoDisableTimerId != 0)
            {
                SkillScheduler.CancelTimer(gameObject.scene, autoDisableTimerId);
                autoDisableTimerId = 0;
            }
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                autoDisableTimerId = SkillScheduler.ScheduleDelayCallback(this, _autoDisableAfterSeconds, () =>
                {
                    autoDisableTimerId = 0;
                    SetEnable(false);
                });
            }
            else
            {
                SkillPlayback.CountLegacyCoroutine();
                AutoDisableCo = StartCoroutine(AutoDisableLater(_autoDisableAfterSeconds));
            }
        }

        /// <summary>
        /// Launch the projectile to its current forward direction. The damage detection will be enabled in the same time.
        /// </summary>
        public void Launch() {
            Launch(is2D? transform.right:transform.forward);
        }

        /// <summary>
        /// Launch the projectile to the specified direction. The damage detection will be enabled in the same time.
        /// </summary>
        /// <param name="_direction"></param>
        public void Launch(Vector3 _direction) {
            Launch(_direction, null);
        }

        public void Launch(Vector3 direction, SkillAttributeSnapshot snapshot)
        {
            if (projectileLaunched) return;
            if (ProjectileMode != ProjectileModes.Disable) SkillPlayback.EnsureResourceLoader(gameObject);
            var dealer = snapshot == null ? ProjectileDealer() : GameManager.GetEntityByRuntimeId(snapshot.DealerId);
            if ((snapshot != null || dealer != null) && ProjectileMode != ProjectileModes.Disable)
            {
                projectileAttributes = snapshot ?? SkillAttributeSnapshot.Capture(dealer);
                mRuntime.CasterSnapshot = projectileAttributes;
                if (mRuntime.RootState.InvolvedEntityDic != null) SetDealerEntity(dealer);
            }
            if (is2D) direction.z = 0F;
            transform.parent = null;
            if (is2D)
            {
                transform.right = direction;
            }
            else
            {
                transform.forward = direction;
            }
            seekingTarget = null;
            life = 0F;
            if (ProjectileMode == ProjectileModes.PhysicsDrive)
            {
                if (mRigid != null)
                {
                    mRigid.useGravity = ProjectileUseGravity;
#if UNITY_6000_0_OR_NEWER
                    mRigid.linearVelocity = Vector3.zero;
#else
                    mRigid.velocity = Vector3.zero;
#endif
                    mRigid.AddForce(transform.forward * ProjectileSpeed * mRigid.mass, ForceMode.Impulse);
                }
                if (mRigid2D != null)
                {
                    mRigid2D.gravityScale = ProjectileUseGravity?ProjectileGravity:0F;
#if UNITY_6000_0_OR_NEWER
                    mRigid2D.linearVelocity = Vector3.zero;
#else
                    mRigid2D.velocity = Vector3.zero;
#endif
                    mRigid2D.AddForce(new Vector2 (transform.forward.x, transform.forward.y) * ProjectileSpeed * mRigid2D.mass, ForceMode2D.Impulse);
                }
            }
            SetEnable(true);
            projectileLaunched = true;
            if (SGD_Settings.Instance.DebugLevel >= 2) Debug.Log("<CombatDamage> -> Launch(" + direction+") > "+gameObject.name);
        }


        
        /// <summary>
        /// Perform a Physics detection for Raycast|SphereCast|Overlap_Sphere|Overlap_Capsule
        /// </summary>
        public void PhysicsCast()
        {
            if (is2D) return;
            if (!PhysicsDetection || PhysicsType == PhysicsTypes.Trigger_Collider || PhysicsType == PhysicsTypes.Rigidbody_Collider || Time.frameCount % PhysicsInterval != 0 || !Enable) return;
            switch (PhysicsType)
            {
                case PhysicsTypes.Raycast:
                    if (Physics.Raycast(GetPhysicsPos(), GetPhysicsDir(), out hit, Distance, PhysicsLayerMask, IgnoreTriggerColliders ? QueryTriggerInteraction.Ignore : QueryTriggerInteraction.Collide))
                    {
                        VerifyObject(hit.collider.gameObject);
                    }
                    break;
                case PhysicsTypes.SphereCast:
                    if (Physics.SphereCast(GetPhysicsPos(), Radius, GetPhysicsDir(), out hit, Distance, PhysicsLayerMask, IgnoreTriggerColliders ? QueryTriggerInteraction.Ignore : QueryTriggerInteraction.Collide))
                    {
                        VerifyObject(hit.collider.gameObject);
                    }
                    break;
                case PhysicsTypes.Overlap_Sphere:
                    _hitCount= Physics.OverlapSphereNonAlloc(GetPhysicsPos(), Radius, _3dCols,PhysicsLayerMask, IgnoreTriggerColliders ? QueryTriggerInteraction.Ignore : QueryTriggerInteraction.Collide);
                    VerifyContacts(_3dCols, _hitCount);
                    break;
                case PhysicsTypes.Overlap_Capsule:
                    _hitCount = Physics.OverlapCapsuleNonAlloc(GetPhysicsPos(), GetPhysicsPos() + GetPhysicsDir() * Distance, Radius, _3dCols, PhysicsLayerMask, IgnoreTriggerColliders ? QueryTriggerInteraction.Ignore : QueryTriggerInteraction.Collide);
                    VerifyContacts(_3dCols, _hitCount);
                    break;
            }
        }

        /// <summary>
        /// Perform a Physics2D detection for Raycast|SphereCast|Overlap_Sphere|Overlap_Capsule
        /// </summary>
        public void Physics2DCast()
        {
            if (!is2D) return;
            if (!PhysicsDetection || PhysicsType == PhysicsTypes.Trigger_Collider || PhysicsType == PhysicsTypes.Rigidbody_Collider || Time.frameCount % PhysicsInterval != 0 || !Enable) return;
            filter.useTriggers = !IgnoreTriggerColliders;
            filter.minDepth = min2dDepth;
            filter.maxDepth = max2dDepth;
            filter.layerMask = PhysicsLayerMask;
            filter.useLayerMask = true;
            filter.useDepth = true;
            filter.useTriggers = true;

            switch (PhysicsType)
            {
                case PhysicsTypes.Raycast:
                    if (Physics2D.Raycast(GetPhysics2dPos(), GetPhysics2dDir(),filter,_hits, Distance)>0)
                    {
                        VerifyObject(_hits[0].collider.gameObject);
                    }
                    break;
                case PhysicsTypes.SphereCast:
                    if (Physics2D.CircleCast(GetPhysics2dPos(), Radius, GetPhysics2dDir(), filter, _hits, Distance)>0)
                    {
                        VerifyObject(_hits[0].collider.gameObject);
                    }
                    break;
                case PhysicsTypes.Overlap_Sphere:
                    _hitCount = Physics2D.OverlapCircle(GetPhysics2dPos(), Radius, filter, _cols);
                    VerifyContacts(_cols, _hitCount);
                    break;
                case PhysicsTypes.Overlap_Capsule:
                    float _angle = Vector3.Angle(GetPhysics2dDir(), new Vector3(0F, 1F, 0F));
                    if (GetPhysics2dDir().y < 0F) _angle = -_angle;
                    _hitCount = Physics2D.OverlapCapsule(GetPhysics2dPos(),new Vector2(Distance, Radius*2F),CapsuleDirection2D.Horizontal,_angle, filter, _cols);
                    VerifyContacts(_cols, _hitCount);
                    break;
            }
        }

        private void VerifyContacts<T>(T[] contacts, int count) where T : Component
        {
            try
            {
                for (int i = 0; i < count; i++)
                    if (contacts[i]) VerifyObject(contacts[i].gameObject);
            }
            finally
            {
                System.Array.Clear(contacts, 0, count);
            }
        }

        /// <summary>
        /// Sets a dynamic variable in the visual graph object by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public override void SetDynamicValue(string _uid, float _value)
        {
            foreach (var obj in DynamicFloatList)
            {
                if (obj.uid == _uid) obj.value = _value;
            }
            base.SetDynamicValue(_uid, _value);
        }
        /// <summary>
        /// Manually triggers the damage calculation. Triggers are included in the calculation.
        /// </summary>
        public void DealDamage()
            => DealDamageEvent(null);

        private bool DealDamageEvent(ulong? eventId, System.Action<int, Entity, float, float> onSettled = null, SkillDamageReport.Cast replay = null, SkillAttributeSnapshot snapshot = null, bool startSkill = false, IReadOnlyList<Entity> targets = null, SkillCastTrace trace = null)
        {
            if (!PhysicsDetection && !mRuntime.RootState.HasEntityBinding("Target") && TargetEntity is EntityComponent configuredTarget)
                SetTargetEntity(configuredTarget.mData);
            var savedAttributes = snapshot ?? (impactHost ? mRuntime.CasterSnapshot : projectileAttributes);
            if (savedAttributes != null)
                SetDealerEntity(GameManager.GetEntityByRuntimeId(savedAttributes.DealerId));
            else if (GetDealerEntity() == null)
            {
                var dealer = ProjectileDealer();
                if (dealer != null) SetDealerEntity(dealer);
            }
            if (GetTargetEntity() == null)
            {
                if (SGD_Settings.Instance.DebugLevel > 0) Debug.LogError("<CombatDamage> -> DealDamage() failed: Target Entity is not set.");
                return false;
            }
            if (!GetTargetEntity().AvailableForInteraction) return false;
            if (startSkill && !CanStartCast(GetDealerEntity())) return false;
            foreach (var obj in DynamicFloatList) SetDynamicValue(obj.uid, obj.value);
            if (projectileLaunched && ProjectileMode != ProjectileModes.Disable)
            {
                SpawnProjectileEffect(HitTargetEffectPrefabBinding, HitTargetDuration, transform.position);
                if(DestroyOnHitTarget) Destroy(gameObject,Mathf.Clamp(DamageCoolDown*0.8F,Time.fixedDeltaTime*2F,0.3F));
            }
            bool _success = IfTriggerThenPerformAction(eventId, onSettled, replay, snapshot, targets, trace);
            if (SGD_Settings.Instance.DebugLevel >= 2) Debug.Log("<CombatDamage> -> DealDamage() > isTriggered:" + _success);
            return _success;
        }
        private void SpawnProjectileEffect(SkillPrefabBinding binding, float duration, Vector3 position)
        {
            if (binding == null || !binding.TryGetAddress(out string address)) return;
            SkillWorldEffectPlayback.Spawn(
                gameObject.scene,
                address,
                position,
                Quaternion.identity,
                Vector3.one,
                duration,
                CombatClock.Now());
        }

        /// <summary>
        /// Manually deals damage to the provided target. Triggers are included in the calculation.
        /// </summary>
        /// <param name="_target"></param>
        public void DealDamage(Entity _target)
        {
            SetTargetEntity(_target);
            UpdateInstanceEntity();
            DealDamage();
        }
        /// <summary>
        /// Manually deals damage to the provided target with the provided dealer. Triggers are included in the calculation.
        /// </summary>
        /// <param name="_dealer"></param>
        /// <param name="_target"></param>
        public void DealDamage(Entity _dealer, Entity _target)
        {
            SetDealerEntity(_dealer);
            SetTargetEntity(_target);
            UpdateInstanceEntity();
            DealDamage();
        }

        // Explicit active casting is separate from physics contacts, snapshot continuations and replay records.
        public ISkillExternalTargetProvider ExternalTargetProvider { get; set; }

        public bool TryCastSkillFromProvider(Entity dealer, ISkillExternalTargetProvider externalTargets,
            System.Action<int, Entity, float, float> onSettled = null, SkillCastTrace trace = null)
            => TryCastSkill(SkillCastTargets.ResolveFromProvider(mGraph, dealer, externalTargets ?? ExternalTargetProvider), onSettled, trace);

        public bool TryCastSkillWithExternalTargets(Entity dealer, IReadOnlyList<Entity> externalTargets,
            System.Action<int, Entity, float, float> onSettled = null, SkillCastTrace trace = null)
            => TryCastSkill(SkillCastTargets.ResolveWithExternalTargets(mGraph, dealer, externalTargets), onSettled, trace);

        public bool TryCastSkill(Entity dealer, Entity target, System.Action<int, Entity, float, float> onSettled = null, IReadOnlyList<Entity> additionalTargets = null)
            => TryCastSkill(dealer, target, onSettled, additionalTargets, null);

        public bool TryCastSkill(Entity dealer, Entity target, System.Action<int, Entity, float, float> onSettled, IReadOnlyList<Entity> additionalTargets, SkillCastTrace trace,
            ISkillExternalTargetProvider externalTargets = null)
            => TryCastSkill(SkillCastTargets.Resolve(mGraph, dealer, target, additionalTargets, externalTargets ?? ExternalTargetProvider), onSettled, trace);

        public bool TryCastSkill(SkillCastTargets targets, System.Action<int, Entity, float, float> onSettled = null, SkillCastTrace trace = null)
        {
            if (!mGraph || targets.Skill != mGraph || !CanStartCast(targets.Dealer) ||
                (!mGraph.castWithoutTarget && targets.Primary == null)) return false;
            var effectiveExternal = targets.ExternalTargets ?? SkillExternalTargetScope.From(ExternalTargetProvider, targets.Dealer);
            mRuntime.externalTargets = effectiveExternal;
            SetDealerEntity(targets.Dealer);
            SetTargetEntity(targets.Primary);
            UpdateInstanceEntity();
            if (mGraph.castWithoutTarget)
            {
                foreach (var value in DynamicFloatList) SetDynamicValue(value.uid, value.value);
                return IfTriggerThenPerformAction(null, onSettled, targets: targets.Ordered, trace: trace);
            }
            return DealDamageEvent(null, onSettled, startSkill: true, targets: targets.Ordered, trace: trace);
        }

        /// <summary>Replay/network entry point. Supply the same command ID for every target of a cast.</summary>
        public void DealDamage(Entity dealer, Entity target, ulong eventId)
        {
            SetDealerEntity(dealer);
            SetTargetEntity(target);
            UpdateInstanceEntity();
            DealDamageEvent(eventId);
        }

        public void DealDamage(Entity dealer, Entity target, SkillDamageReport.Cast records)
        {
            if (records != null && (records.skill != mGraph || dealer == null || records.casterRuntimeId != dealer.RuntimeId))
                throw new System.ArgumentException("战报已绑定到另一招或另一施放者。", nameof(records));
            SetDealerEntity(dealer);
            SetTargetEntity(target);
            UpdateInstanceEntity();
            DealDamageEvent(null, replay: records);
        }

        /// <summary>Resolve another target or a delayed effect of the same cast with its original inputs.</summary>
        public void DealDamageFromSnapshot(SkillAttributeSnapshot snapshot, Entity target, ulong? eventId = null)
        {
            if (snapshot == null) throw new System.ArgumentNullException(nameof(snapshot));
            SetTargetEntity(target);
            UpdateInstanceEntity();
            DealDamageEvent(eventId, snapshot: snapshot);
        }

        /// <summary>Observes damage and shield consumption after a formula impact settles.</summary>
        public void DealDamageObserved(Entity dealer, Entity target, System.Action<int, Entity, float, float> onSettled)
        {
            SetDealerEntity(dealer);
            SetTargetEntity(target);
            UpdateInstanceEntity();
            DealDamageEvent(null, onSettled);
        }

        private bool derivedEntry;
        private bool startingDeathrattle;
        private ulong deathrattleCasterId;
        private bool IsActiveSkillCast =>
            UsesActiveCastTargetCount && !mRuntime.isBuffTick && !(mGraph is SkillFormula);
        private bool CanStartCast(Entity caster) => caster != null && (caster.AvailableForInteraction ||
            startingDeathrattle && deathrattleCasterId == caster.RegisteredId) &&
            (!IsActiveSkillCast || SkillTagRuntime.CanActivate(caster, mGraph?.tagRules));
        internal void StartDerived(GraphObject graph, Entity caster, Entity target, int level, GraphRuntimeState parent,
            DerivedSkillSettings settings, PassiveSnapshotMode snapshotMode, string address, bool deathrattle)
        {
            mGraph = graph;
            impactHost = SkillPlayback.On(this);
            Init();
            if (!inited) return;
            derivedEntry = true;
            mRuntime.RootState.isPassiveDerivedCast = true;
            mRuntime.RootState.passiveChainDepth = parent.RootState.passiveChainDepth + (parent.isPassiveHost ? 0 : 1);
            if (snapshotMode == PassiveSnapshotMode.SourceSnapshotOrLive)
            {
                var inherited = parent.isPassiveHost ? parent.passiveContext.SourceSnapshot : parent.CasterSnapshot;
                if (inherited?.DealerId == caster.RegisteredId) mRuntime.CasterSnapshot = inherited;
            }
            mRuntime.detachedDerived = !settings.useNormalCastGate;
            mRuntime.trackPassiveDerivedFlights = parent.passiveRunId != 0;
            mRuntime.deathrattleCast = deathrattle;
            mRuntime.passiveGraphAddress = address;
            mRuntime.passiveContext.SetSource(graph);
            mRuntime.passiveContext.SourcePassiveSlotId = parent.passiveContext.SourcePassiveSlotId;
            mRuntime.passiveContext.SourceSkillPath = settings.skillBinding.path;
            mRuntime.passiveContext.SourceSkillGuid = settings.skillBinding.guid;
            SetDynamicValue("skill.level", level);
            var parentExternal = parent.EffectiveExternalTargets;
            mRuntime.externalTargets = parentExternal;
            var targets = settings.reselectTargetsWithSkillRule
                ? SkillCastTargets.Resolve(graph, caster, target, null, parentExternal?.Provider)
                : SkillCastTargets.Direct(graph, caster, target, parentExternal);
            if (settings.useNormalCastGate) SkillCooldownService.TryCast(GameSkillPaths.Current?.cooldownCatalog, this, targets);
            else
            {
                startingDeathrattle = deathrattle;
                deathrattleCasterId = deathrattle ? caster.RegisteredId : 0;
                try { TryCastSkill(targets); }
                finally
                {
                    startingDeathrattle = false;
                    deathrattleCasterId = 0;
                }
            }
        }

        internal static void RunImpactGraph(GraphObject graph, GraphRuntimeState parent, RootRuntimeState inputs,
            SkillPlayback host, Vector3 point, Entity dealer, Entity target, CombatRoll key, bool detached)
        {
            // Each confirmed contact owns its own MCC runtime, including delayed and repeated native actions.
            var go = new GameObject(graph.name + " · 命中结算");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, host.gameObject.scene);
            go.transform.position = point;
            var damage = go.AddComponent<CombatDamage>();
            damage.enabled = false; // Init below. Start must not reset a graph whose delayed actions are running.
            damage.mGraph = graph;
            damage.impactHost = SkillPlayback.On(damage);
            damage.impactHost.RetireAfter(0);
            damage.Init();
            if (!damage.inited) return;
            damage.mRuntime.nativeGraphPath = parent.nativeGraphPath == null
                ? new HashSet<GraphObject>() : new HashSet<GraphObject>(parent.nativeGraphPath);
            damage.mRuntime.nativeGraphPath.Add(graph);
            damage.mRuntime.trace = parent.trace;
            damage.mRuntime.traceOwner = parent.traceOwner;
            damage.mRuntime.traceTrigger = parent.traceTrigger;
            damage.mRuntime.traceEmitter = parent.traceEmitter;
            damage.mRuntime.traceFlight = parent.traceFlight;
            damage.mRuntime.traceSegment = parent.traceSegment;
            HitReactionGraphReference.Retain(go, parent.ReactionGraphAddress);
            damage.mRuntime.InheritPassiveSource(parent);
            PassiveGraphReference.Retain(go, parent.passiveGraphAddress);
            if (!detached) damage.mRuntime.passiveRunId = parent.passiveRunId;
            damage.mRuntime.ReactionGraphAddress = parent.ReactionGraphAddress;
            damage.mRuntime.RootState.hitReactionDepth = parent.RootState.hitReactionDepth;
            damage.mRuntime.RootState.isHitReaction = parent.RootState.isHitReaction;
            damage.mRuntime.RootState.AttackerSnapshot = parent.RootState.AttackerSnapshot;
            damage.mRuntime.CasterSnapshot = parent.CasterSnapshot;
            damage.mRuntime.projectileContact = parent.projectileContact || detached;
            damage.mRuntime.contactDirection = parent.contactDirection;
            damage.mRuntime.hitPoint = point;
            damage.mRuntime.hitOrigin = parent.hitOrigin;
            damage.mRuntime.contactNumber = parent.contactNumber;
            damage.mRuntime.sourceCastVersion = parent.sourceCastVersion;
            damage.mRuntime.sourceGraphInstanceId = parent.sourceGraphInstanceId;
            damage.mRuntime.socketMotions = parent.socketMotions;
            if (!detached) damage.mRuntime.InheritCastOwner(parent);
            foreach (var input in inputs.DynamicVariableDic) damage.SetDynamicValue(input.Key, input.Value);
            damage.DealDamage(dealer, target, key.Key);
        }

        /// <summary>
        /// Ignores all triggers and directly performs all actions. An integer hash is required for caching the result.
        /// </summary>
        /// <param name="_hash"></param>
        public void PerformAction(int _hash)
        {
            if (!inited) return;
            if (IsActiveSkillCast && !SkillTagRuntime.CanActivate(GetDealerEntity(), mGraph?.tagRules)) return;
            SetCastRandomKey(unchecked((uint)_hash));
            PrepareCastSnapshot(null);
            RunCastActions(_hash);
        }

        private void PrepareCastSnapshot(SkillAttributeSnapshot snapshot)
        {
            if (!impactHost) mRuntime.CasterSnapshot = snapshot ?? projectileAttributes;
            if (!mRuntime.RootState.isHitReaction) mRuntime.EnsureCasterSnapshot(GetDealerEntity());
        }

        private void RunCastActions(int _hash, System.Action<int, Entity, float, float> onSettled = null, SkillDamageReport.Cast replay = null, IReadOnlyList<Entity> targets = null, SkillCastTrace trace = null)
        {
            mRuntime.Hash = _hash;
            if (impactHost && !derivedEntry)
            {
                if (mRuntime.socketMotions == null && mGraph.RootSet.Actions.Exists(node => node.socketBake?.enabled == true))
                    mRuntime.socketMotions = new Dictionary<ulong, SkillSocketBake.Playback>();
                currentRootInstance.RunActions(this, mRuntime);
                return;
            }
            // A graph running on an already launched physical projectile owns its on-hit actions.
            bool released = projectileLaunched && ProjectileMode != ProjectileModes.Disable;
            var owner = released ? null : GetDealerEntity();
            bool isActiveCast = !released && owner != null && !mRuntime.isBuffTick &&
                !(mGraph is HitReactionGraph or PassiveSkillGraph or SkillFormula);
            if (isActiveCast && mGraph.tagRules != null)
                SkillTagRuntime.CancelMatching(owner, mGraph.tagRules);
            var cast = mRuntime.ForCast(owner, mRuntime.CasterSnapshot);
            cast.sourceGraphInstanceId = gameObject.GetInstanceID();
            cast.projectileContact = released;
            cast.trace = trace;
            if (mGraph.RootSet.Actions.Exists(node => node.socketBake?.enabled == true))
                cast.socketMotions = new Dictionary<ulong, SkillSocketBake.Playback>();
            trace?.Begin();
            cast.orderedTargets = SkillTargetRoster.Capture(targets);
            if (cast.externalTargets == null && ExternalTargetProvider != null)
                cast.externalTargets = SkillExternalTargetScope.From(ExternalTargetProvider, owner);
            if (cast.CasterSnapshot != null && cast.externalTargets != null)
                cast.CasterSnapshot.ExternalTargets = cast.externalTargets;
            if (!released && !(mGraph is HitReactionGraph or PassiveSkillGraph))
            {
                cast.RootState.DynamicVariableDic[SkillDynamicVariables.CastTargetCountKey] =
                    mGraph.castWithoutTarget ? 0 : (cast.orderedTargets?.Count ?? (GetTargetEntity() != null ? 1 : 0));
                cast.RootState.DynamicVariableDic[SkillDynamicVariables.CastTargetDistanceKey] =
                    ResolveCastTargetDistance(cast.orderedTargets);
                cast.RootState.DynamicVariableDic[SkillDynamicVariables.ExternalTargetCountKey] =
                    cast.EffectiveExternalTargets?.Count ?? -1;
            }
            if (mGraph.RootSet.Actions.Exists(node => node.ClassName is "SelectTarget" or "CountTargets" || SkillPresentationTargets.UsesRule(node) ||
                ((SkillProjectile.IsLaunch(node) || SkillProjectile.IsImpactLaunch(node)) &&
                 (node.ActiveAimRule || node.aimConditions?.Count > 0))))
                cast.castProjectileHits = new HashSet<ulong>();
            cast.onDamageSettled = onSettled;
            cast.replay = replay;
            if (isActiveCast && mGraph.tagRules != null && mGraph.tagRules.RequiresActiveLease)
                SkillTagRuntime.BeginActiveSkillLease(owner, this, mGraph, owner.CastInterruptionVersion, cast.sourceCastVersion);
            if (PassiveSkillRunner.HasActivePassives && !released && owner != null && !(mGraph is HitReactionGraph) &&
                !(mGraph is PassiveSkillGraph) && !mRuntime.RootState.isPassiveDerivedCast)
            {
                cast.passiveContext.SetSource(mGraph);
                using var scope = CombatPassiveEventBus.Enter(cast);
                CombatPassiveEventBus.NotifySkillCast(owner, targets?.Count > 0 ? targets[0] : GetTargetEntity(), mGraph, cast.sourceCastVersion);
            }
            currentRootInstance.RunActions(this, cast);
        }
        /// <summary>
        /// Returns whether all trigger nodes are triggered. An integer hash is required for caching the result.
        /// </summary>
        /// <param name="_hash"></param>
        /// <returns></returns>
        private bool UsesActiveCastTargetCount =>
            mGraph && !(mGraph is HitReactionGraph or PassiveSkillGraph) &&
            !(impactHost && !derivedEntry) &&
            !(projectileLaunched && ProjectileMode != ProjectileModes.Disable);

        private int ResolveCastTargetCount(IReadOnlyList<Entity> targets)
        {
            if (!mGraph || mGraph.castWithoutTarget) return 0;
            if (targets != null) return targets.Count;
            return GetTargetEntity() != null ? 1 : 0;
        }

        private float ResolveCastTargetDistance(IReadOnlyList<Entity> targets)
        {
            if (!mGraph || mGraph.castWithoutTarget) return -1f;
            var primary = targets != null && targets.Count > 0 ? targets[0] : (targets == null ? GetTargetEntity() : null);
            var dealer = GetDealerEntity();
            return SkillCastTargets.ComputeActorDistance(dealer?.RuntimeId ?? 0, primary?.RuntimeId ?? 0);
        }

        public bool isTriggered(int _hash)
        {
            if (!inited) return false;
            if (IsActiveSkillCast && !SkillTagRuntime.CanActivate(GetDealerEntity(), mGraph?.tagRules)) return false;
            SetCastRandomKey(unchecked((uint)_hash));
            PrepareCastSnapshot(null);
            if (UsesActiveCastTargetCount)
            {
                mRuntime.RootState.SetDynamicVariableFloat(SkillDynamicVariables.CastTargetCountKey, ResolveCastTargetCount(null));
                mRuntime.RootState.SetDynamicVariableFloat(SkillDynamicVariables.CastTargetDistanceKey, ResolveCastTargetDistance(null));
                mRuntime.RootState.SetDynamicVariableFloat(SkillDynamicVariables.ExternalTargetCountKey,
                    (mRuntime.EffectiveExternalTargets ?? SkillExternalTargetScope.From(ExternalTargetProvider, GetDealerEntity()))?.Count ?? -1);
            }
            PrepareCastLevelVariables();
            return TestTriggers(_hash);
        }

        private void PrepareCastLevelVariables()
        {
            if (mGraph == null || mGraph is PassiveSkillGraph or HitReactionGraph or SkillFormula ||
                (impactHost && !derivedEntry)) return;

            var variables = mRuntime.RootState.DynamicVariableDic;
            int level = variables.TryGetValue("skill.level", out float rawLevel)
                ? Mathf.Max(1, Mathf.RoundToInt(rawLevel)) : 1;
            var table = mGraph.skillLevelTable;
            if (table != null && table.rows != null)
            {
                foreach (var row in table.rows)
                {
                    if (row?.fields == null) continue;
                    foreach (var field in row.fields)
                        if (field != null && !string.IsNullOrWhiteSpace(field.key)) variables.Remove("level." + field.key);
                }
                if (table.rows.Exists(row => row != null && row.level == level)) table.Read(level, variables);
            }
            variables["skill.level"] = level;
        }

        private bool TestTriggers(int _hash)
        {
            ResetRuntime();
            mRuntime.Hash = _hash;
            bool _result = true;
            
            foreach (var obj in currentRootInstance.ActiveTriggers)
            {
                if (SGD_Settings.Instance.DebugLevel >= 2) Debug.Log("<CombatDamage> -> isTriggered:" +  obj.Uid );
                if (!obj.isActive(mRuntime)) _result = false;
            }
            return _result;
        }
        /// <summary>
        /// Calculates the triggers. If all are triggered, it performs all actions and returns the trigger result.
        /// </summary>
        /// <returns></returns>
        public bool IfTriggerThenPerformAction()
            => IfTriggerThenPerformAction(null);

        private bool IfTriggerThenPerformAction(ulong? eventId, System.Action<int, Entity, float, float> onSettled = null, SkillDamageReport.Cast replay = null, SkillAttributeSnapshot snapshot = null, IReadOnlyList<Entity> targets = null, SkillCastTrace trace = null)
        {
            if (!inited) return false;
            if (IsActiveSkillCast && !SkillTagRuntime.CanActivate(GetDealerEntity(), mGraph?.tagRules)) return false;
            SetCastRandomKey(eventId);
            PrepareCastSnapshot(snapshot);
            if (UsesActiveCastTargetCount)
            {
                mRuntime.RootState.SetDynamicVariableFloat(SkillDynamicVariables.CastTargetCountKey, ResolveCastTargetCount(targets));
                mRuntime.RootState.SetDynamicVariableFloat(SkillDynamicVariables.CastTargetDistanceKey, ResolveCastTargetDistance(targets));
                mRuntime.RootState.SetDynamicVariableFloat(SkillDynamicVariables.ExternalTargetCountKey,
                    (mRuntime.EffectiveExternalTargets ?? SkillExternalTargetScope.From(ExternalTargetProvider, GetDealerEntity()))?.Count ?? -1);
            }
            int _hash = currentRootInstance.GenerateInstanceHash();
            mRuntime.Hash = _hash;
            PrepareCastLevelVariables();
            bool _triggered = TestTriggers(_hash);
            if (_triggered) RunCastActions(_hash, onSettled, replay, targets, trace);
#if UNITY_EDITOR
            if (SGD_Settings.Instance.GraphDebugMode)
            {
                if (GameSkillPaths.UseCoroutineFreeScheduler)
                {
                    var capturedRuntime = mRuntime;
                    SkillScheduler.ScheduleDelayCallback(this, currentRootInstance.GetLatestDelay(), () =>
                    {
                        if (!this) return;
                        SkillScheduler.ScheduleDelayCallback(this, 0f, () =>
                        {
                            if (this && currentRootInstance != null && mGraph)
                                Debug.Log(currentRootInstance.GenerateGraphDebugText("****This is a debug text of [" + gameObject.name + "] DealDamage() with GraphObject[" + mGraph.name + "], copy this text and paste in the Debug panel of 'Graph View' window.****", capturedRuntime));
                        });
                    });
                }
                else
                {
                    SkillPlayback.CountLegacyCoroutine();
                    StartCoroutine(DebugCo(mRuntime, currentRootInstance.GetLatestDelay()));
                }
                Debug.Log(currentRootInstance.GenerateGraphDebugText("****This is a debug text of [" + gameObject.name + "] DealDamage() with GraphObject[" + mGraph.name + "], copy this text and paste in the Debug panel of 'Graph View' window.****", mRuntime));
            }
#endif
            return _triggered;
        }
        #endregion

        IEnumerator DebugCo(GraphRuntimeState _runtime, float _delay)
        {
            yield return new WaitForSeconds(_delay);
            yield return 1;
            Debug.Log(currentRootInstance.GenerateGraphDebugText("****This is a debug text of [" + gameObject.name + "] DealDamage() with GraphObject[" + mGraph.name + "], copy this text and paste in the Debug panel of 'Graph View' window.****", _runtime));
        }
    }
}
