using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SoftKitty
{
    // Weak keys keep the cache local to a scene actor. Never put this object in a cast or flight.
    internal sealed class SkillActorBindings
    {
        private static readonly ConditionalWeakTable<EntityComponent, SkillActorBindings> actors = new();
        private readonly EntityComponent actor;
        private readonly Dictionary<string, Transform> anchors = new();
        private Dictionary<string, List<Transform>> duplicates;
        private GameObject model;
        private int childCount = -1;
        private Transform root;
        private int hierarchyCount;
        private List<BoxCollider> boxes;
        internal int Revision { get; private set; }
        internal UnitHitBoneTiltDriver.Rig TiltRig;
        internal HitReactionClipPlayer Reaction;
        private List<SkillClipPlayer> players;
        private List<Animator> animators;
        private CharacterController controller;
        private Rigidbody body;
        private Collider collider;

        internal void BindMovement()
        {
            controller = actor.GetComponent<CharacterController>();
            body = actor.GetComponent<Rigidbody>();
            collider = actor.GetComponent<Collider>();
        }

        internal void Movement(out CharacterController motor, out Rigidbody rigidbody, out Collider shape)
        {
            if ((!ReferenceEquals(controller, null) && !controller) || (!ReferenceEquals(body, null) && !body) ||
                (!ReferenceEquals(collider, null) && !collider)) BindMovement();
            motor = controller;
            rigidbody = body;
            shape = controller && controller.enabled ? controller : collider;
        }

        internal void Register(SkillClipPlayer player)
        {
            players ??= new List<SkillClipPlayer>(1);
            if (!players.Contains(player)) players.Add(player);
        }

        internal void Unregister(SkillClipPlayer player) => players?.Remove(player);

        internal bool HasCastClip()
        {
            if (players != null)
                foreach (var player in players)
                    if (player && player.IsPlayingOrLoading && player.transform.IsChildOf(actor.transform)) return true;
            return false;
        }

        internal void SetClipSpeed(float scale)
        {
            if (players != null)
                foreach (var player in players)
                    if (player && player.transform.IsChildOf(actor.transform)) player.SetPlaySpeed(scale);
            if (Reaction) Reaction.SetPlaySpeed(scale);
        }

        internal List<Animator> Animators()
        {
            if (animators == null)
            {
                animators = new List<Animator>();
                actor.GetComponentsInChildren(true, animators);
                for (int i = animators.Count - 1; i >= 0; i--)
                    if (animators[i].GetComponentInParent<EntityComponent>() != actor) animators.RemoveAt(i);
            }
            return animators;
        }

        internal Animator ActiveAnimator()
        {
            foreach (var animator in Animators())
                if (animator && animator.gameObject.activeInHierarchy && animator.transform.IsChildOf(actor.transform))
                    return animator;
            return null;
        }

        private SkillActorBindings(EntityComponent owner)
        {
            actor = owner;
            owner.RuntimeEntityChanged += Reset;
        }

        internal static SkillActorBindings For(EntityComponent actor)
        {
            if (!actors.TryGetValue(actor, out var bindings))
            {
                bindings = new SkillActorBindings(actor);
                actors.Add(actor, bindings);
            }
            var model = actor.ActiveModelInstance;
            int count = actor.transform.childCount;
            if (!ReferenceEquals(model, bindings.model) || count != bindings.childCount)
            {
                bindings.InvalidateModel();
                bindings.model = model;
                bindings.childCount = count;
            }
            return bindings;
        }

        private void Reset(ulong id)
        {
            // Unregister runs before the reaction runner receives the old ID. The tilt rig
            // stays available for its final pose restore and is discarded by Clear.
            if (id == 0 && actor) SetClipSpeed(1f);
            boxes?.Clear();
            controller = null;
            body = null;
            collider = null;
            players?.Clear();
            Reaction = null;
            model = null;
            InvalidateModel();
        }

        private void InvalidateModel()
        {
            Revision++;
            anchors.Clear();
            duplicates?.Clear();
            animators = null;
            root = null;
        }

        internal Transform Anchor(string name)
        {
            // Empty name here means the projectile root, distinct from a cue on the actor itself.
            var owner = actor.transform;
            if (root && root.IsChildOf(owner))
            {
                if (!string.IsNullOrEmpty(name) && anchors.TryGetValue(name, out var cached))
                {
                    if (cached && cached.IsChildOf(owner))
                    {
                        var active = ActiveAnchor(name, cached);
                        if (active) return active;
                        if (hierarchyCount == owner.hierarchyCount) return Fallback(name);
                    }
                }
                else if (hierarchyCount == owner.hierarchyCount) return Fallback(name);
            }

            InvalidateModel();
            hierarchyCount = owner.hierarchyCount;
            foreach (var bone in actor.GetComponentsInChildren<Transform>(true))
            {
                string key = bone.name;
                if (anchors.TryAdd(key, bone)) continue;
                // A skin swap can toggle two same-named sockets without moving either.
                duplicates ??= new Dictionary<string, List<Transform>>();
                if (!duplicates.TryGetValue(key, out var others))
                    duplicates.Add(key, others = new List<Transform>());
                others.Add(bone);
            }
            root = OriginalSkillVisualAction.ActorRoot(actor.transform);
            if (!string.IsNullOrEmpty(name) && anchors.TryGetValue(name, out var found))
            {
                var active = ActiveAnchor(name, found);
                if (active) return active;
            }
            return Fallback(name);
        }

        private Transform ActiveAnchor(string name, Transform first)
        {
            if (first.gameObject.activeInHierarchy) return first;
            if (duplicates != null && duplicates.TryGetValue(name, out var others))
                foreach (var bone in others)
                    if (bone && bone.gameObject.activeInHierarchy && bone.IsChildOf(actor.transform)) return bone;
            return null;
        }

        private Transform Fallback(string name)
        {
            if (name == "weapon_r" && anchors.TryGetValue("Bip01 R Hand", out var hand) &&
                hand && hand.IsChildOf(actor.transform))
            {
                var active = ActiveAnchor("Bip01 R Hand", hand);
                if (active) return active;
            }
            return root.gameObject.activeInHierarchy ? root : actor.transform;
        }

        // The action resolves an unambiguous disabled box at release. Never substitute a
        // replacement with the same name when an in-flight window loses its original box.
        internal void RememberBox(BoxCollider box)
        {
            boxes ??= new List<BoxCollider>();
            for (int i = boxes.Count - 1; i >= 0; --i)
            {
                if (boxes[i] == box) return;
                if (!boxes[i] || !boxes[i].transform.IsChildOf(actor.transform)) boxes.RemoveAt(i);
            }
            boxes.Add(box);
        }

        internal BoxCollider FindBox(int id)
        {
            if (boxes == null) return null;
            for (int i = boxes.Count - 1; i >= 0; i--)
            {
                var box = boxes[i];
                if (!box || !box.transform.IsChildOf(actor.transform)) boxes.RemoveAt(i);
                else if (box.GetInstanceID() == id) return box.gameObject.activeInHierarchy ? box : null;
            }
            return null;
        }
    }
}
