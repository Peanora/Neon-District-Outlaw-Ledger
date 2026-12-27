using System.Collections.Generic;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace NeonDistrict.Gameplay.AI
{
    public sealed class PedestrianAgent
    {
        public GameObject Root;
        public Transform Transform;
        public Vector3 WaypointA;
        public Vector3 WaypointB;
        public bool HeadingToB;
        public float WalkSpeed;
        public float CurrentSpeed;
        public bool IsAvoiding;
        public float DistanceTraveled;
        public PlayableGraph Graph;
        public AnimationMixerPlayable Mixer;
        public bool HasGraph;
    }

    public class CityPedestrianManager : MonoBehaviour
    {
        [Header("Pedestrian Budget (RTX 4060 1080p)")]
        [SerializeField] private int maxPedestrians = 8;
        [SerializeField] private float minWalkSpeed = 1.45f;
        [SerializeField] private float maxWalkSpeed = 2.05f;
        [SerializeField] private float avoidRadius = 3.2f;

        private readonly List<PedestrianAgent> _agents = new List<PedestrianAgent>();
        private Transform _container;
        private Transform _playerTransform;
        private RealisticAssetCatalog _catalog;

        // Sidewalk patrol segments along the 4 quadrants (clear of roadbeds, lamps, and buildings)
        private static readonly (Vector3 a, Vector3 b)[] SidewalkRoutes =
        {
            (new Vector3(12.2f, NeonDistrictWorldBuilder.SidewalkHeight, 15f), new Vector3(12.2f, NeonDistrictWorldBuilder.SidewalkHeight, 68f)),
            (new Vector3(-12.2f, NeonDistrictWorldBuilder.SidewalkHeight, 15f), new Vector3(-12.2f, NeonDistrictWorldBuilder.SidewalkHeight, 68f)),
            (new Vector3(-12.2f, NeonDistrictWorldBuilder.SidewalkHeight, -15f), new Vector3(-12.2f, NeonDistrictWorldBuilder.SidewalkHeight, -68f)),
            (new Vector3(12.2f, NeonDistrictWorldBuilder.SidewalkHeight, -15f), new Vector3(12.2f, NeonDistrictWorldBuilder.SidewalkHeight, -68f)),
            (new Vector3(15f, NeonDistrictWorldBuilder.SidewalkHeight, 12.2f), new Vector3(68f, NeonDistrictWorldBuilder.SidewalkHeight, 12.2f)),
            (new Vector3(-15f, NeonDistrictWorldBuilder.SidewalkHeight, 12.2f), new Vector3(-68f, NeonDistrictWorldBuilder.SidewalkHeight, 12.2f)),
            (new Vector3(-15f, NeonDistrictWorldBuilder.SidewalkHeight, -12.2f), new Vector3(-68f, NeonDistrictWorldBuilder.SidewalkHeight, -12.2f)),
            (new Vector3(15f, NeonDistrictWorldBuilder.SidewalkHeight, -12.2f), new Vector3(68f, NeonDistrictWorldBuilder.SidewalkHeight, -12.2f))
        };

        public int ActivePedestrianCount => _agents.Count;
        public IReadOnlyList<PedestrianAgent> Agents => _agents;
        public int TotalAvoidanceEvents { get; private set; }
        public bool IsPaused { get; set; }

        public void Initialize(RealisticAssetCatalog catalog, Transform playerTransform = null, int? countOverride = null)
        {
            _catalog = catalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _playerTransform = playerTransform;

            if (countOverride.HasValue)
            {
                maxPedestrians = Mathf.Clamp(countOverride.Value, 1, 16);
            }

            ClearExisting();

            var holder = new GameObject("CityPedestrians");
            holder.transform.SetParent(transform, false);
            _container = holder.transform;

            SpawnPedestrians();
        }

        public void SetPlayerTransform(Transform playerTransform)
        {
            _playerTransform = playerTransform;
        }

        private void SpawnPedestrians()
        {
            if (_catalog == null || _catalog.playerCharacterPrefab == null) return;

            for (int i = 0; i < maxPedestrians; i++)
            {
                var route = SidewalkRoutes[i % SidewalkRoutes.Length];
                float t = Mathf.Repeat(0.2f + (i / (float)Mathf.Max(1, maxPedestrians)) * 0.6f, 0.85f);
                Vector3 pos = Vector3.Lerp(route.a, route.b, t);
                Vector3 dir = (route.b - route.a).normalized;

                var root = new GameObject($"AI_Pedestrian_{i + 1}");
                root.transform.SetParent(_container, false);
                root.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, Vector3.up));

                var model = Instantiate(_catalog.playerCharacterPrefab, root.transform);
                model.name = "PedestrianModel";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                foreach (var c in model.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;
                }

                // Calibrate upright human height (~1.72m-1.80m) and ground feet cleanly on sidewalk
                float targetHeight = 1.72f + (i % 3) * 0.04f;
                var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                if (bounds.size.y > 0.01f)
                {
                    float scale = Mathf.Clamp(targetHeight / bounds.size.y, 0.01f, 10f);
                    model.transform.localScale *= scale;
                    bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                    float yOffset = root.transform.position.y - bounds.min.y;
                    if (!float.IsNaN(yOffset) && !float.IsInfinity(yOffset))
                    {
                        model.transform.position += new Vector3(0f, yOffset, 0f);
                    }
                }

                var agent = new PedestrianAgent
                {
                    Root = root,
                    Transform = root.transform,
                    WaypointA = route.a,
                    WaypointB = route.b,
                    HeadingToB = (i % 2) == 0,
                    WalkSpeed = Mathf.Lerp(minWalkSpeed, maxWalkSpeed, (i % 4) / 3f),
                    CurrentSpeed = 0f,
                    IsAvoiding = false,
                    DistanceTraveled = 0f
                };

                SetupWalkPlayable(model, agent);
                _agents.Add(agent);
            }
        }

        private void SetupWalkPlayable(GameObject model, PedestrianAgent agent)
        {
            var animator = HumanoidRuntimeAnimationDriver.ConfigureModel(model, _catalog);
            var walkClip = HumanoidRuntimeAnimationDriver.Usable(_catalog.walkClip) ? _catalog.walkClip : _catalog.idleClip;
            if (!HumanoidRuntimeAnimationDriver.Usable(walkClip)) return;
            var idleClip = HumanoidRuntimeAnimationDriver.Usable(_catalog.idleClip) ? _catalog.idleClip : walkClip;

            var graph = PlayableGraph.Create($"PedestrianGraph_{agent.Root.name}");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var mixer = AnimationMixerPlayable.Create(graph, 2);

            var idlePlayable = AnimationClipPlayable.Create(graph, idleClip);
            var walkPlayable = AnimationClipPlayable.Create(graph, walkClip);
            idlePlayable.SetApplyFootIK(true);
            walkPlayable.SetApplyFootIK(true);
            graph.Connect(idlePlayable, 0, mixer, 0);
            graph.Connect(walkPlayable, 0, mixer, 1);
            mixer.SetInputWeight(0, 0f);
            mixer.SetInputWeight(1, 1f);

            var output = AnimationPlayableOutput.Create(graph, "PedAnimator", animator);
            output.SetSourcePlayable(mixer);
            graph.Play();
            graph.Evaluate(0f);

            agent.Graph = graph;
            agent.Mixer = mixer;
            agent.HasGraph = true;
        }

        private void FixedUpdate()
        {
            if (IsPaused || Time.timeScale <= 0f || _agents.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            for (int i = 0; i < _agents.Count; i++)
            {
                UpdatePedestrian(_agents[i], dt);
            }
        }

        private void UpdatePedestrian(PedestrianAgent agent, float dt)
        {
            if (agent == null || agent.Transform == null) return;

            Vector3 target = agent.HeadingToB ? agent.WaypointB : agent.WaypointA;
            Vector3 pos = agent.Transform.position;
            Vector3 toTarget = target - pos;
            toTarget.y = 0f;

            if (toTarget.magnitude < 0.75f)
            {
                agent.HeadingToB = !agent.HeadingToB;
                target = agent.HeadingToB ? agent.WaypointB : agent.WaypointA;
                toTarget = target - pos;
                toTarget.y = 0f;
            }

            Vector3 dir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : Vector3.forward;

            bool shouldAvoid = ShouldYieldForPlayer(pos, dir);
            if (shouldAvoid && !agent.IsAvoiding)
            {
                TotalAvoidanceEvents++;
            }
            agent.IsAvoiding = shouldAvoid;

            float desiredSpeed = shouldAvoid ? 0f : agent.WalkSpeed;
            agent.CurrentSpeed = Mathf.MoveTowards(agent.CurrentSpeed, desiredSpeed, 6.0f * dt);

            if (agent.CurrentSpeed > 0.02f)
            {
                float step = agent.CurrentSpeed * dt;
                Vector3 nextPos = pos + dir * step;
                nextPos.y = NeonDistrictWorldBuilder.SidewalkHeight;
                agent.Transform.position = nextPos;
                agent.DistanceTraveled += step;

                Quaternion targetRot = Quaternion.LookRotation(dir, Vector3.up);
                agent.Transform.rotation = Quaternion.Slerp(agent.Transform.rotation, targetRot, Mathf.Clamp01(8f * dt));
            }

            if (agent.HasGraph && agent.Graph.IsValid())
            {
                float walkWeight = agent.CurrentSpeed > 0.2f ? 1f : 0f;
                agent.Mixer.SetInputWeight(0, 1f - walkWeight);
                agent.Mixer.SetInputWeight(1, walkWeight);
                HumanoidRuntimeAnimationDriver.Advance(agent.Graph, agent.Mixer, dt);
            }
        }

        private bool ShouldYieldForPlayer(Vector3 pedPos, Vector3 moveDir)
        {
            if (_playerTransform == null) return false;
            Vector3 toPlayer = _playerTransform.position - pedPos;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            return dist < avoidRadius && Vector3.Dot(toPlayer.normalized, moveDir) > 0.25f;
        }

        private void ClearExisting()
        {
            for (int i = 0; i < _agents.Count; i++)
            {
                if (_agents[i].HasGraph && _agents[i].Graph.IsValid())
                {
                    _agents[i].Graph.Destroy();
                }
            }
            _agents.Clear();

            if (_container != null)
            {
                Destroy(_container.gameObject);
                _container = null;
            }
        }

        private void OnDestroy()
        {
            ClearExisting();
        }
    }
}
