using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    public sealed class UnitFlash : MonoBehaviour
    {
        private sealed class Slot
        {
            public Renderer renderer;
            public int index;
            public readonly MaterialPropertyBlock original = new MaterialPropertyBlock();
        }

        private static readonly int IsHit = Shader.PropertyToID("_IsHit");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private readonly List<Slot> slots = new List<Slot>();
        private readonly List<Renderer> renderers = new List<Renderer>();
        private readonly List<Material> materials = new List<Material>();
        private MaterialPropertyBlock working;
        private int activeSlots;
        private ulong unitId;
        private EntityComponent actor;

        private EntityComponent Owner()
        {
            var unit = GameManager.GetEntityByRuntimeId(unitId);
            return unit != null && actor && actor.isActiveAndEnabled && actor.mData == unit ? actor : null;
        }
        private double endsAt;

        private void Awake() => working = new MaterialPropertyBlock();

        internal int ActiveSlotCount => activeSlots;

        internal void Play(EntityComponent owner, float seconds)
        {
            ulong id = owner.mData?.RuntimeId ?? 0;
            if (id != unitId) Restore();
            actor = owner;
            unitId = id;
            endsAt = Time.timeAsDouble + seconds;
            enabled = true;
            if (activeSlots > 0) return;
            CaptureAndApplyRenderers(owner);
        }

        internal void RefreshPendingRenderers()
        {
            var actor = Owner();
            if (!enabled || activeSlots > 0 || !actor)
                return;
            if (Time.timeAsDouble + 0.000001 >= endsAt)
            {
                enabled = false;
                return;
            }
            CaptureAndApplyRenderers(actor);
        }

        private void CaptureAndApplyRenderers(EntityComponent owner)
        {
            if (working == null) working = new MaterialPropertyBlock();
            owner.GetComponentsInChildren(false, renderers);
            foreach (var renderer in renderers)
            {
                if (!(renderer is SkinnedMeshRenderer || renderer is MeshRenderer) ||
                    !renderer.enabled || renderer.GetComponentInParent<EntityComponent>() != owner) continue;
                renderer.GetSharedMaterials(materials);
                for (int index = 0; index < materials.Count; index++)
                {
                    var material = materials[index];
                    if (!material) continue;
                    bool nativeFlash = material.HasFloat(IsHit);
                    int tint = material.HasColor(BaseColor) ? BaseColor : ColorId;
                    if (!nativeFlash && !material.HasColor(tint)) continue;

                    if (activeSlots == slots.Count) slots.Add(new Slot());
                    var slot = slots[activeSlots++];
                    slot.renderer = renderer;
                    slot.index = index;
                    renderer.GetPropertyBlock(slot.original, index);
                    // An empty per-material block inherits the renderer-wide properties.
                    if (slot.original.isEmpty) renderer.GetPropertyBlock(working);
                    else renderer.GetPropertyBlock(working, index);
                    if (nativeFlash) working.SetFloat(IsHit, 1f);
                    else
                    {
                        Color color = working.HasColor(tint) ? working.GetColor(tint) : material.GetColor(tint);
                        Color bright = Color.Lerp(color, Color.white, .5f) * 2f;
                        bright.a = color.a;
                        working.SetColor(tint, bright);
                    }
                    renderer.SetPropertyBlock(working, index);
                }
            }
            renderers.Clear();
            materials.Clear();
            working.Clear();
        }

        private void Update()
        {
            if (!Owner() || Time.timeAsDouble + 0.000001 >= endsAt)
                enabled = false;
        }

        private void OnDisable() => Restore();

        private void Restore()
        {
            for (int i = 0; i < activeSlots; i++)
            {
                var slot = slots[i];
                if (slot.renderer) slot.renderer.SetPropertyBlock(slot.original.isEmpty ? null : slot.original, slot.index);
                slot.renderer = null;
                slot.original.Clear();
            }
            activeSlots = 0;
            unitId = 0;
            actor = null;
        }
    }
}
