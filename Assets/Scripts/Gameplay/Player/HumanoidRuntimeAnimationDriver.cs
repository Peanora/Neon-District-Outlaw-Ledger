using System.Collections.Generic;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace NeonDistrict.Gameplay.Player
{
    [DisallowMultipleComponent]
    // Recheck the driver's colliders after mount and equipment callbacks, before physics.
    [DefaultExecutionOrder(200)]
    public sealed class HumanoidRuntimeAnimationDriver : MonoBehaviour
    {
        private readonly Dictionary<string, int> slots = new Dictionary<string, int>();
        private PlayableGraph graph;
        private AnimationMixerPlayable mixer;
        private int firstOneShot;
        private string loop;
        private string oneShot;
        private string locomotion = "Idle";
        private ThirdPersonPlayerRig footRig;
        private bool restoreController;
        private readonly List<Collider> driverColliders = new List<Collider>();
        private readonly HashSet<Collider> suspendedColliders = new HashSet<Collider>();
        private Transform spine, head, leftArm, rightArm;
        private SkinnedMeshRenderer headSkin, bodySkin;
        private Mesh poseMesh;
        private readonly List<Vector3> vertices = new List<Vector3>();

        public Transform CharacterVisualRoot { get; private set; }
        public Transform RightHand { get; private set; }
        public Animator Animator { get; private set; }
        public bool IsDriving { get; private set; }
        public string CurrentAction => IsDriving ? "DrivingLoop" : oneShot ?? loop;
        public double CurrentTime => graph.IsValid() && CurrentAction != null && slots.TryGetValue(CurrentAction, out int slot)
            ? mixer.GetInput(slot).GetTime() : 0d;
        public string LastFailureReason { get; private set; }

        internal static Transform ResolveRightHand(Animator animator, Transform visualRoot)
        {
            if (animator && animator.avatar && animator.avatar.isValid && animator.isHuman)
            {
                var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                if (hand) return hand;
            }
            if (visualRoot)
            {
                foreach (var bone in visualRoot.GetComponentsInChildren<Transform>(true))
                    if (bone.name == "swat:RightHand") return bone;
            }
            return null;
        }

        internal static Animator ConfigureModel(GameObject model, RealisticAssetCatalog catalog)
        {
            foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skin.updateWhenOffscreen = true;
            // A scene wrapper may have an empty Animator above the imported skeleton.
            Animator animator = null;
            foreach (var candidate in model.GetComponentsInChildren<Animator>(true))
            {
                if (!animator) animator = candidate;
                if (!candidate.avatar || !candidate.avatar.isValid || !candidate.avatar.isHuman) continue;
                animator = candidate;
                break;
            }
            if (!animator) animator = model.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var avatar = animator.avatar;
            var fallback = catalog != null ? catalog.locomotionAvatar : null;
            if ((!avatar || !avatar.isValid || !avatar.isHuman) && fallback && fallback.isValid && fallback.isHuman)
                animator.avatar = fallback;
            return animator;
        }

        public void Initialize(Transform visualRoot, RealisticAssetCatalog catalog)
        {
            SetDriving(false);
            footRig = GetComponent<ThirdPersonPlayerRig>();
            if (graph.IsValid()) graph.Destroy();
            slots.Clear();
            CharacterVisualRoot = visualRoot;
            loop = oneShot = null;
            locomotion = "Idle";
            if (!visualRoot)
            {
                Animator = null;
                RightHand = null;
                LastFailureReason = "缺少角色视觉根节点";
                return;
            }
            Animator = ConfigureModel(visualRoot.gameObject, catalog);
            spine = null;
            headSkin = bodySkin = null;
            if (Animator.avatar && Animator.avatar.isValid && Animator.isHuman)
            {
                spine = Animator.GetBoneTransform(HumanBodyBones.Spine);
                head = Animator.GetBoneTransform(HumanBodyBones.Head);
                leftArm = Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                rightArm = Animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                foreach (var skin in visualRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (skin.name.Contains("Soldier_head")) headSkin = skin;
                    if (skin.name.Contains("Soldier_body")) bodySkin = skin;
                }
            }
            RightHand = ResolveRightHand(Animator, visualRoot);

            if (!catalog)
            {
                LastFailureReason = "缺少动作资源目录";
                return;
            }
            graph = PlayableGraph.Create("PlayerHumanoid");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, 0);
            Add("Idle", catalog.idleClip);
            Add("Walk", catalog.walkClip);
            Add("Run", catalog.runClip);
            Add("Jump", catalog.jumpClip ?? catalog.inAirClip);
            Add("CrouchIdle", catalog.crouchIdleClip);
            Add("CrouchWalk", catalog.crouchWalkClip);
            Add("RifleAimIdle", catalog.rifleAimIdleClip);
            Add("PistolIdle", catalog.pistolIdleClip);
            Add("DrivingLoop", catalog.drivingLoopClip);
            firstOneShot = slots.Count;
            Add("RifleFire", catalog.rifleFireClip);
            Add("PistolShoot", catalog.pistolShootClip);
            Add("PistolReload", catalog.pistolReloadClip);
            var output = AnimationPlayableOutput.Create(graph, "Player", Animator);
            output.SetSourcePlayable(mixer);
            graph.Play();
            // Keep a return pose for one-shots even if the idle FBX failed to import.
            if (TrySetLoop(StandingPose))
            {
                mixer.SetInputWeight(slots[loop], 1f);
                graph.Evaluate(0f);
            }
        }

        private void Add(string action, AnimationClip clip)
        {
            if (!Usable(clip)) return;
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(true);
            int slot = slots.Count;
            mixer.SetInputCount(slot + 1);
            graph.Connect(playable, 0, mixer, slot);
            slots.Add(action, slot);
        }

        internal static bool Usable(AnimationClip clip) =>
            clip && !clip.legacy && !clip.empty && clip.length > 0f && !float.IsInfinity(clip.length);

        private bool Validate(string action, bool shot)
        {
            bool isShot = action == "RifleFire" || action == "PistolShoot" || action == "PistolReload";
            if (string.IsNullOrEmpty(action) || shot != isShot || !graph.IsValid() ||
                !slots.ContainsKey(action) || (shot && IsDriving))
            {
                LastFailureReason = $"动作缺失、无效或当前不支持 ({action})";
                return false;
            }
            LastFailureReason = null;
            return true;
        }

        public bool TrySetLoop(string action)
        {
            if (!Validate(action, false)) return false;
            if (action == "DrivingLoop") return SetDriving(true);
            if (IsDriving)
            {
                LastFailureReason = $"驾驶中无法切换步行动作 ({action})";
                return false;
            }
            if (loop == action) return true;
            loop = action;
            mixer.GetInput(slots[action]).SetTime(0);
            return true;
        }

        public bool TryPlayAction(string action) => TryPlayOneShot(action);

        public bool TryPlayOneShot(string action)
        {
            if (!Validate(action, true)) return false;
            oneShot = action;
            mixer.GetInput(slots[action]).SetTime(0);
            return true;
        }

        public bool SetDriving(bool driving)
        {
            if (IsDriving == driving)
            {
                if (driving) SuspendDriverCollisions();
                return true;
            }
            if (driving && !Validate("DrivingLoop", false)) return false;
            IsDriving = driving;
            oneShot = null;
            if (driving)
            {
                mixer.GetInput(slots["DrivingLoop"]).SetTime(0);
                if (footRig) footRig.ResetFootMotion();
                // The mount normally disables the capsule first and owns its restoration.
                restoreController = footRig && footRig.Controller && footRig.Controller.enabled;
                SuspendDriverCollisions();
            }
            else
            {
                foreach (var collider in suspendedColliders)
                    if (collider) collider.enabled = true;
                suspendedColliders.Clear();
                if (restoreController && footRig && footRig.Controller) footRig.Controller.enabled = true;
                restoreController = false;
            }
            return true;
        }

        private void FixedUpdate()
        {
            if (IsDriving) SuspendDriverCollisions();
        }

        private void SuspendDriverCollisions()
        {
            if (!footRig) return;
            // Mounting reparents the animated model out of CharacterVisual. Equipment
            // and respawn logic can add or re-enable colliders before a physics step.
            footRig.GetComponentsInChildren(true, driverColliders);
            foreach (var part in driverColliders)
            {
                if (!part.enabled || part.isTrigger) continue;
                if (part != footRig.Controller) suspendedColliders.Add(part);
                part.enabled = false;
            }
            driverColliders.Clear();
        }

        private string StandingPose => slots.ContainsKey("Idle") ? "Idle" :
            slots.ContainsKey("RifleAimIdle") ? "RifleAimIdle" :
            slots.ContainsKey("PistolIdle") ? "PistolIdle" : "Idle";

        internal void SetLocomotion(string action)
        {
            if (locomotion == action) return;
            if (TrySetLoop(action == "Idle" ? StandingPose : action)) locomotion = action;
        }

        private void Update() => EvaluatePose(Time.deltaTime);

        public void EvaluatePose(float dt)
        {
            if (!graph.IsValid() || dt <= 0f) return;
            if (CurrentAction == null) return;
            int active = slots[CurrentAction];
            float blend = 1f - Mathf.Exp(-18f * dt);
            for (int i = 0; i < slots.Count; i++)
                mixer.SetInputWeight(i, Mathf.Lerp(mixer.GetInputWeight(i), i == active ? 1f : 0f, blend));
            Advance(graph, mixer, dt, firstOneShot);
            BalanceTorso();
            if (oneShot != null)
            {
                var shot = (AnimationClipPlayable)mixer.GetInput(active);
                if (shot.GetTime() >= shot.GetAnimationClip().length) oneShot = null;
            }
        }

        private void BalanceTorso()
        {
            if (!spine || !head || !leftArm || !rightArm || !headSkin || !bodySkin ||
                !headSkin.sharedMesh || !bodySkin.sharedMesh ||
                headSkin.sharedMesh.vertexCount == 0 || bodySkin.sharedMesh.vertexCount == 0) return;

            // The mixer has already blended the pose. Measure it before renderer bounds refresh.
            var offset = HorizontalSkinOffset();
            const float target = .07f;
            if (offset.sqrMagnitude <= target * target) return;
            var gaze = head.rotation;
            var left = leftArm.rotation;
            var right = rightArm.rotation;

            void SetSpine(Quaternion rotation)
            {
                spine.rotation = rotation;
                head.rotation = gaze;
                leftArm.rotation = left;
                rightArm.rotation = right;
            }

            // The body mesh moves with the spine too. Re-sample without advancing the clip.
            float remaining = 42f;
            for (int pass = 0; pass < 3 && remaining > 0f; pass++)
            {
                float height = Mathf.Max(.25f, head.position.y - spine.position.y);
                float angle = Mathf.Atan2(offset.magnitude - target, height * .85f) * Mathf.Rad2Deg;
                angle = Mathf.Min(angle, Mathf.Min(28f, remaining));
                var previous = spine.rotation;
                SetSpine(Quaternion.AngleAxis(angle, Vector3.Cross(offset, Vector3.up)) * previous);
                var residual = HorizontalSkinOffset();
                if (residual.sqrMagnitude >= offset.sqrMagnitude)
                {
                    SetSpine(previous);
                    break;
                }
                if (residual.sqrMagnitude <= .09f * .09f) break;
                offset = residual;
                remaining -= angle;
            }
        }

        private Vector3 HorizontalSkinOffset() =>
            Vector3.ProjectOnPlane(SkinnedCenter(headSkin) - SkinnedCenter(bodySkin), Vector3.up);

        private Vector3 SkinnedCenter(SkinnedMeshRenderer skin)
        {
            if (!poseMesh) poseMesh = new Mesh { name = "Player pose sample" };
            skin.BakeMesh(poseMesh, false);
            poseMesh.GetVertices(vertices);
            var matrix = skin.transform.localToWorldMatrix;
            var min = matrix.MultiplyPoint3x4(vertices[0]);
            var max = min;
            for (int i = 1; i < vertices.Count; i++)
            {
                var point = matrix.MultiplyPoint3x4(vertices[i]);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
            return (min + max) * .5f;
        }

        // Manual sampling keeps read-only, non-looping FBX clips advancing past their first cycle.
        internal static void Advance(PlayableGraph graph, AnimationMixerPlayable mixer, float dt, int firstOneShot = int.MaxValue)
        {
            for (int i = 0; i < mixer.GetInputCount(); i++)
            {
                var input = mixer.GetInput(i);
                if (!input.IsValid() || mixer.GetInputWeight(i) <= 0f) continue;
                var clip = ((AnimationClipPlayable)input).GetAnimationClip();
                if (!Usable(clip)) continue;
                double time = input.GetTime() + dt;
                input.SetTime(i >= firstOneShot
                    ? System.Math.Min(time, clip.length) : time % clip.length);
            }
            graph.Evaluate(0f);
        }

        private void OnDestroy()
        {
            SetDriving(false);
            if (graph.IsValid()) graph.Destroy();
            if (!poseMesh) return;
            if (Application.isPlaying) Destroy(poseMesh);
            else DestroyImmediate(poseMesh);
        }
    }
}
