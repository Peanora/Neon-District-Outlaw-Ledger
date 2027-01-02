using System.Collections.Generic;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace NeonDistrict.Gameplay.AI
{
    public enum PedestrianBehaviorState
    {
        Patrol = 0,
        Fleeing = 1,
        Despawning = 2
    }

    public sealed class PedestrianAgent
    {
        public int AgentIndex;
        public int RouteIndex;
        public int VariantIndex;
        public GameObject Root;
        public Transform Transform;
        public Vector3 WaypointA;
        public Vector3 WaypointB;
        public bool HeadingToB;
        public float WalkSpeed;
        public float FleeSpeed;
        public float CurrentSpeed;
        public bool IsAvoiding;
        public float DistanceTraveled;
        public PedestrianBehaviorState State;
        public Vector3 ThreatOrigin;
        public float SafeFleeDistance;
        public float FleeTimer;
        public float StuckTimer;
        public float DespawnTimer;
        public Vector3 MoveDirection;
        public float IdleWeight;
        public float WalkWeight;
        public float RunWeight;
        public bool HasRunClip;
        public bool IsActiveInPool;
        public PlayableGraph Graph;
        public AnimationMixerPlayable Mixer;
        public bool HasGraph;
    }

    public class CityPedestrianManager : MonoBehaviour
    {
        private const int MaxPoolCapacity = 16;
        private const float WorldSafeLimit = 86f;
        private const float DespawnDurationSeconds = 0.25f;
        private static readonly float[] PatrolSteerAngles = { 42f, -42f, 75f, -75f };
        private static readonly float[] FleeSteerMagnitudes = { 25f, 50f, 75f, 90f, 115f, 135f };

        [Header("Pedestrian Budget (RTX 4060 1080p)")]
        [SerializeField] private int maxPedestrians = 8;
        [SerializeField] private float minWalkSpeed = 1.45f;
        [SerializeField] private float maxWalkSpeed = 2.05f;
        [SerializeField] private float minFleeSpeed = 4.6f;
        [SerializeField] private float maxFleeSpeed = 5.6f;
        [SerializeField] private float avoidRadius = 3.2f;
        [SerializeField] private float obstacleProbeDistance = 2.35f;
        [SerializeField] private float pedestrianSeparationRadius = 1.2f;

        private readonly List<PedestrianAgent> _activeAgents = new List<PedestrianAgent>();
        private readonly List<PedestrianAgent> _pooledAgents = new List<PedestrianAgent>();
        private readonly RaycastHit[] _obstacleHits = new RaycastHit[8];
        private MaterialPropertyBlock _variantBlock;
        private Transform _container;
        private Transform _playerTransform;
        private RealisticAssetCatalog _catalog;
        private int _targetPedestrianCount;
        private int _nextAgentSerial;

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

        // Two-tone district palettes applied via MaterialPropertyBlock (preserves PBR maps per G3D-08)
        private static readonly (Color primary, Color secondary)[] DistrictPalettes =
        {
            (new Color(0.68f, 0.78f, 0.90f, 1f), new Color(0.32f, 0.42f, 0.56f, 1f)), // Commercial cool slate
            (new Color(0.90f, 0.78f, 0.64f, 1f), new Color(0.52f, 0.40f, 0.30f, 1f)), // Residential warm ochre
            (new Color(0.72f, 0.84f, 0.70f, 1f), new Color(0.36f, 0.48f, 0.38f, 1f)), // Industrial olive
            (new Color(0.88f, 0.70f, 0.76f, 1f), new Color(0.46f, 0.32f, 0.40f, 1f))  // Nightlife burgundy
        };

        public int ActivePedestrianCount => _activeAgents.Count;
        public int TargetPedestrianCount => _targetPedestrianCount;
        public int PooledPedestrianCount => _pooledAgents.Count;
        public IReadOnlyList<PedestrianAgent> Agents => _activeAgents;
        public int TotalAvoidanceEvents { get; private set; }
        public int TotalPanicEvents { get; private set; }
        public int TotalRecoveryEvents { get; private set; }
        public string LastThreatReason { get; private set; } = string.Empty;
        public Vector3 LastThreatOrigin { get; private set; }
        public bool IsPaused { get; set; }

        public int FleeingPedestrianCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _activeAgents.Count; i++)
                {
                    if (_activeAgents[i].State == PedestrianBehaviorState.Fleeing) count++;
                }
                return count;
            }
        }

        public void Initialize(RealisticAssetCatalog catalog, Transform playerTransform = null, int? countOverride = null)
        {
            _catalog = catalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _playerTransform = playerTransform;
            _variantBlock ??= new MaterialPropertyBlock();

            if (countOverride.HasValue)
            {
                maxPedestrians = Mathf.Clamp(countOverride.Value, 0, MaxPoolCapacity);
            }

            ClearExisting();

            var holder = new GameObject("CityPedestrians");
            holder.transform.SetParent(transform, false);
            _container = holder.transform;

            _targetPedestrianCount = Mathf.Clamp(maxPedestrians, 0, MaxPoolCapacity);
            ReconcileActivePool(immediate: true);
        }

        public void SetPlayerTransform(Transform playerTransform)
        {
            _playerTransform = playerTransform;
        }

        public void ApplyTargetCount(int targetCount, bool immediate = false)
        {
            _targetPedestrianCount = Mathf.Clamp(targetCount, 0, MaxPoolCapacity);
            ReconcileActivePool(immediate);
        }

        public int NotifyThreat(Vector3 threatOrigin, float radius, string reason = "Threat")
        {
            if (radius <= 0.05f || _activeAgents.Count == 0) return 0;

            LastThreatOrigin = threatOrigin;
            LastThreatReason = string.IsNullOrWhiteSpace(reason) ? "Threat" : reason;

            float radiusSqr = radius * radius;
            float safeDist = Mathf.Max(radius + 14f, 26f);
            int affected = 0;

            for (int i = 0; i < _activeAgents.Count; i++)
            {
                var agent = _activeAgents[i];
                if (agent == null || agent.Transform == null || agent.State == PedestrianBehaviorState.Despawning)
                {
                    continue;
                }

                Vector3 delta = agent.Transform.position - threatOrigin;
                delta.y = 0f;
                if (delta.sqrMagnitude > radiusSqr) continue;

                if (agent.State != PedestrianBehaviorState.Fleeing)
                {
                    TotalPanicEvents++;
                }

                agent.State = PedestrianBehaviorState.Fleeing;
                agent.ThreatOrigin = threatOrigin;
                agent.SafeFleeDistance = safeDist;
                agent.FleeTimer = Mathf.Max(agent.FleeTimer, 3.2f);
                agent.StuckTimer = 0f;
                agent.IsAvoiding = false;
                affected++;
            }

            return affected;
        }

        private void ReconcileActivePool(bool immediate)
        {
            if (_container == null) return;

            // Cancel pending despawns if target count rose again
            for (int i = _activeAgents.Count - 1; i >= 0 && _activeAgents.Count <= _targetPedestrianCount; i--)
            {
                if (_activeAgents[i].State == PedestrianBehaviorState.Despawning)
                {
                    _activeAgents[i].State = PedestrianBehaviorState.Patrol;
                    _activeAgents[i].DespawnTimer = 0f;
                }
            }

            // Activate pooled or spawn new agents up to target count
            while (_activeAgents.Count < _targetPedestrianCount)
            {
                PedestrianAgent agent = AcquireOrCreateAgent();
                if (agent == null) break;
                _activeAgents.Add(agent);
            }

            // Recycle excess agents (immediately or smoothly via Despawning state)
            int excess = _activeAgents.Count - _targetPedestrianCount;
            if (excess <= 0) return;

            for (int i = _activeAgents.Count - 1; i >= 0 && excess > 0; i--)
            {
                var agent = _activeAgents[i];
                if (immediate)
                {
                    RecycleAgentAt(i);
                    excess--;
                }
                else if (agent.State != PedestrianBehaviorState.Despawning)
                {
                    agent.State = PedestrianBehaviorState.Despawning;
                    agent.DespawnTimer = DespawnDurationSeconds;
                    excess--;
                }
            }
        }

        private PedestrianAgent AcquireOrCreateAgent()
        {
            if (_pooledAgents.Count > 0)
            {
                int last = _pooledAgents.Count - 1;
                var reused = _pooledAgents[last];
                _pooledAgents.RemoveAt(last);
                ResetAgentOnRoute(reused, reused.RouteIndex);
                reused.Root.SetActive(true);
                reused.IsActiveInPool = true;
                if (reused.HasGraph && reused.Graph.IsValid())
                {
                    reused.Graph.Play();
                }
                return reused;
            }

            return SpawnSinglePedestrian(_nextAgentSerial++);
        }

        private PedestrianAgent SpawnSinglePedestrian(int index)
        {
            int routeIdx = index % SidewalkRoutes.Length;
            var route = SidewalkRoutes[routeIdx];
            float t = Mathf.Repeat(0.2f + (index / (float)Mathf.Max(1, Mathf.Max(maxPedestrians, 4))) * 0.6f, 0.85f);
            Vector3 pos = Vector3.Lerp(route.a, route.b, t);
            Vector3 dir = (route.b - route.a).normalized;

            var root = new GameObject($"AI_Pedestrian_{index + 1}");
            root.transform.SetParent(_container, false);
            root.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, Vector3.up));

            GameObject model = null;
            if (_catalog != null && _catalog.playerCharacterPrefab != null)
            {
                model = Instantiate(_catalog.playerCharacterPrefab, root.transform);
                model.name = "PedestrianModel";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                foreach (var c in model.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;
                }

                // Calibrate upright human height (~1.72m-1.80m) and ground feet cleanly on sidewalk (G3D-01)
                float targetHeight = 1.72f + (index % 3) * 0.04f;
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
            }
            else
            {
                model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                model.name = "PedestrianFallbackModel";
                model.transform.SetParent(root.transform, false);
                model.transform.localPosition = new Vector3(0f, 0.88f, 0f);
                model.transform.localScale = new Vector3(0.45f, 0.88f, 0.45f);
                var col = model.GetComponent<Collider>();
                if (col != null) col.enabled = false;
            }

            int variantIdx = index % DistrictPalettes.Length;
            ApplyTwoToneVariant(model, variantIdx);

            var agent = new PedestrianAgent
            {
                AgentIndex = index,
                RouteIndex = routeIdx,
                VariantIndex = variantIdx,
                Root = root,
                Transform = root.transform,
                WaypointA = route.a,
                WaypointB = route.b,
                HeadingToB = (index % 2) == 0,
                WalkSpeed = Mathf.Lerp(minWalkSpeed, maxWalkSpeed, (index % 4) / 3f),
                FleeSpeed = Mathf.Lerp(minFleeSpeed, maxFleeSpeed, (index % 4) / 3f),
                CurrentSpeed = 0f,
                IsAvoiding = false,
                DistanceTraveled = 0f,
                State = PedestrianBehaviorState.Patrol,
                MoveDirection = dir,
                IsActiveInPool = true
            };

            if (_catalog != null && _catalog.playerCharacterPrefab != null)
            {
                SetupLocomotionPlayable(model, agent);
            }

            return agent;
        }

        private void ApplyTwoToneVariant(GameObject model, int variantIdx)
        {
            if (model == null) return;
            _variantBlock ??= new MaterialPropertyBlock();
            var palette = DistrictPalettes[variantIdx % DistrictPalettes.Length];
            var renderers = model.GetComponentsInChildren<Renderer>(true);

            for (int r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                if (renderer == null) continue;
                var sharedMats = renderer.sharedMaterials;
                int slotCount = sharedMats != null && sharedMats.Length > 0 ? sharedMats.Length : 1;

                for (int m = 0; m < slotCount; m++)
                {
                    Color tint = ((r + m) % 2 == 0) ? palette.primary : palette.secondary;
                    _variantBlock.Clear();
                    _variantBlock.SetColor("_BaseColor", tint);
                    _variantBlock.SetColor("_Color", tint);
                    renderer.SetPropertyBlock(_variantBlock, m);
                }
            }
        }

        private void SetupLocomotionPlayable(GameObject model, PedestrianAgent agent)
        {
            var walkClip = _catalog.walkClip ?? _catalog.idleClip;
            var idleClip = _catalog.idleClip ?? walkClip;
            var runClip = _catalog.runClip ?? walkClip;
            if (walkClip == null) return;

            var animator = model.GetComponentInChildren<Animator>() ?? model.AddComponent<Animator>();
            animator.applyRootMotion = false;
            if (animator.avatar == null && _catalog.locomotionAvatar != null)
            {
                animator.avatar = _catalog.locomotionAvatar;
            }

            var graph = PlayableGraph.Create($"PedestrianGraph_{agent.Root.name}");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            var mixer = AnimationMixerPlayable.Create(graph, 3);

            var idlePlayable = AnimationClipPlayable.Create(graph, idleClip);
            var walkPlayable = AnimationClipPlayable.Create(graph, walkClip);
            var runPlayable = AnimationClipPlayable.Create(graph, runClip);
            graph.Connect(idlePlayable, 0, mixer, 0);
            graph.Connect(walkPlayable, 0, mixer, 1);
            graph.Connect(runPlayable, 0, mixer, 2);

            mixer.SetInputWeight(0, 0f);
            mixer.SetInputWeight(1, 1f);
            mixer.SetInputWeight(2, 0f);

            var output = AnimationPlayableOutput.Create(graph, "PedAnimator", animator);
            output.SetSourcePlayable(mixer);
            graph.Play();

            agent.Graph = graph;
            agent.Mixer = mixer;
            agent.HasGraph = true;
            agent.HasRunClip = _catalog.runClip != null;
            agent.IdleWeight = 0f;
            agent.WalkWeight = 1f;
            agent.RunWeight = 0f;
        }

        private void ResetAgentOnRoute(PedestrianAgent agent, int routeIdx)
        {
            var route = SidewalkRoutes[routeIdx % SidewalkRoutes.Length];
            float t = Mathf.Repeat(0.22f + (agent.AgentIndex % 7) * 0.11f, 0.84f);
            Vector3 pos = Vector3.Lerp(route.a, route.b, t);
            Vector3 dir = (route.b - route.a).normalized;

            agent.RouteIndex = routeIdx % SidewalkRoutes.Length;
            agent.WaypointA = route.a;
            agent.WaypointB = route.b;
            agent.HeadingToB = (agent.AgentIndex % 2) == 0;
            agent.State = PedestrianBehaviorState.Patrol;
            agent.CurrentSpeed = 0f;
            agent.IsAvoiding = false;
            agent.FleeTimer = 0f;
            agent.StuckTimer = 0f;
            agent.DespawnTimer = 0f;
            agent.MoveDirection = dir;
            agent.Transform.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, Vector3.up));
        }

        private void RecycleAgentAt(int activeIndex)
        {
            var agent = _activeAgents[activeIndex];
            _activeAgents.RemoveAt(activeIndex);
            agent.IsActiveInPool = false;
            agent.State = PedestrianBehaviorState.Patrol;
            agent.CurrentSpeed = 0f;
            agent.IsAvoiding = false;
            agent.FleeTimer = 0f;
            agent.DespawnTimer = 0f;

            if (agent.HasGraph && agent.Graph.IsValid())
            {
                agent.Graph.Stop();
            }
            if (agent.Root != null)
            {
                agent.Root.SetActive(false);
            }
            _pooledAgents.Add(agent);
        }

        private void FixedUpdate()
        {
            if (IsPaused || Time.timeScale <= 0f || _activeAgents.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            for (int i = _activeAgents.Count - 1; i >= 0; i--)
            {
                var agent = _activeAgents[i];
                if (agent == null || agent.Transform == null) continue;

                if (agent.State == PedestrianBehaviorState.Despawning)
                {
                    agent.DespawnTimer -= dt;
                    agent.CurrentSpeed = Mathf.MoveTowards(agent.CurrentSpeed, 0f, 8f * dt);
                    UpdateAnimationWeights(agent, isFleeing: false);
                    if (agent.DespawnTimer <= 0f)
                    {
                        RecycleAgentAt(i);
                    }
                    continue;
                }

                if (agent.State == PedestrianBehaviorState.Fleeing)
                {
                    UpdateFleeingPedestrian(agent, i, dt);
                }
                else
                {
                    UpdatePatrollingPedestrian(agent, i, dt);
                }
            }
        }

        private void UpdatePatrollingPedestrian(PedestrianAgent agent, int selfIndex, float dt)
        {
            Vector3 target = agent.HeadingToB ? agent.WaypointB : agent.WaypointA;
            Vector3 pos = agent.Transform.position;
            Vector3 toTarget = target - pos;
            toTarget.y = 0f;

            if (toTarget.magnitude < 0.85f)
            {
                agent.HeadingToB = !agent.HeadingToB;
                target = agent.HeadingToB ? agent.WaypointB : agent.WaypointA;
                toTarget = target - pos;
                toTarget.y = 0f;
            }

            Vector3 desiredDir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : Vector3.forward;
            Vector3 steeredDir = ComputeAvoidanceDirection(agent, selfIndex, pos, desiredDir, out bool mustStop, out bool avoidingObstacle);

            if ((mustStop || avoidingObstacle) && !agent.IsAvoiding)
            {
                TotalAvoidanceEvents++;
            }
            agent.IsAvoiding = mustStop || avoidingObstacle;

            if (mustStop)
            {
                agent.StuckTimer += dt;
                if (agent.StuckTimer > 1.8f)
                {
                    agent.HeadingToB = !agent.HeadingToB;
                    agent.StuckTimer = 0f;
                }
            }
            else
            {
                agent.StuckTimer = Mathf.Max(0f, agent.StuckTimer - dt);
            }

            float targetSpeed = mustStop ? 0f : agent.WalkSpeed;
            agent.CurrentSpeed = Mathf.MoveTowards(agent.CurrentSpeed, targetSpeed, 6.5f * dt);

            MovePedestrian(agent, pos, steeredDir, dt, clampToSidewalkHeight: true);
            UpdateAnimationWeights(agent, isFleeing: false);
        }

        private void UpdateFleeingPedestrian(PedestrianAgent agent, int selfIndex, float dt)
        {
            Vector3 pos = agent.Transform.position;
            Vector3 away = pos - agent.ThreatOrigin;
            away.y = 0f;
            float distFromThreat = away.magnitude;

            Vector3 desiredDir = distFromThreat > 0.05f
                ? (away / distFromThreat)
                : (agent.MoveDirection.sqrMagnitude > 0.01f ? agent.MoveDirection.normalized : Vector3.forward);

            Vector3 steeredDir = ComputeAvoidanceDirection(agent, selfIndex, pos, desiredDir, out bool mustStop, out _);
            if (mustStop)
            {
                // When fleeing near buildings or corners, escape along wide angles or the sidewalk tangent instead of freezing
                if (TryFindFleeEscapeDirection(agent, pos, desiredDir, out Vector3 escapeDir))
                {
                    steeredDir = escapeDir;
                    mustStop = false;
                }
            }

            float targetSpeed = mustStop ? 0f : agent.FleeSpeed;
            agent.CurrentSpeed = Mathf.MoveTowards(agent.CurrentSpeed, targetSpeed, 14f * dt);
            MovePedestrian(agent, pos, steeredDir, dt, clampToSidewalkHeight: false);
            UpdateAnimationWeights(agent, isFleeing: true);

            agent.FleeTimer -= dt;
            bool reachedSafety = agent.FleeTimer <= 0f && distFromThreat >= agent.SafeFleeDistance;
            bool timedOut = agent.FleeTimer <= -5.0f;

            if (reachedSafety || timedOut)
            {
                if (_activeAgents.Count > _targetPedestrianCount)
                {
                    agent.State = PedestrianBehaviorState.Despawning;
                    agent.DespawnTimer = DespawnDurationSeconds;
                }
                else
                {
                    RecoverToNearestSidewalkRoute(agent);
                    TotalRecoveryEvents++;
                }
            }
        }

        private void MovePedestrian(PedestrianAgent agent, Vector3 pos, Vector3 moveDir, float dt, bool clampToSidewalkHeight)
        {
            if (moveDir.sqrMagnitude > 0.0001f)
            {
                agent.MoveDirection = moveDir.normalized;
            }

            if (agent.CurrentSpeed > 0.02f)
            {
                float step = agent.CurrentSpeed * dt;
                Vector3 nextPos = pos + agent.MoveDirection * step;
                nextPos.x = Mathf.Clamp(nextPos.x, -WorldSafeLimit, WorldSafeLimit);
                nextPos.z = Mathf.Clamp(nextPos.z, -WorldSafeLimit, WorldSafeLimit);
                nextPos.y = clampToSidewalkHeight
                    ? NeonDistrictWorldBuilder.SidewalkHeight
                    : SampleGroundHeight(nextPos);

                float actualMoved = Vector3.Distance(
                    new Vector3(pos.x, 0f, pos.z),
                    new Vector3(nextPos.x, 0f, nextPos.z));
                agent.Transform.position = nextPos;
                agent.DistanceTraveled += actualMoved;

                Quaternion targetRot = Quaternion.LookRotation(agent.MoveDirection, Vector3.up);
                agent.Transform.rotation = Quaternion.Slerp(agent.Transform.rotation, targetRot, Mathf.Clamp01(10f * dt));
            }
        }

        private Vector3 ComputeAvoidanceDirection(
            PedestrianAgent agent,
            int selfIndex,
            Vector3 pos,
            Vector3 desiredDir,
            out bool mustStop,
            out bool avoidingObstacle)
        {
            mustStop = false;
            avoidingObstacle = false;

            // 1. Yield to player when patrolling directly toward player
            if (agent.State == PedestrianBehaviorState.Patrol && ShouldYieldForPlayer(pos, desiredDir))
            {
                mustStop = true;
                avoidingObstacle = true;
                return desiredDir;
            }

            // 2. Soft separation from neighboring pedestrians
            Vector3 separation = Vector3.zero;
            float sepSqr = pedestrianSeparationRadius * pedestrianSeparationRadius;
            for (int i = 0; i < _activeAgents.Count; i++)
            {
                if (i == selfIndex) continue;
                var other = _activeAgents[i];
                if (other == null || other.Transform == null) continue;
                Vector3 diff = pos - other.Transform.position;
                diff.y = 0f;
                float sqr = diff.sqrMagnitude;
                if (sqr > 0.0001f && sqr < sepSqr)
                {
                    float weight = 1f - (Mathf.Sqrt(sqr) / pedestrianSeparationRadius);
                    separation += diff.normalized * weight;
                }
            }

            Vector3 candidateDir = (desiredDir + separation * 0.75f);
            candidateDir.y = 0f;
            candidateDir = candidateDir.sqrMagnitude > 0.0001f ? candidateDir.normalized : desiredDir;

            // 3. Forward probe for static props, buildings, roadblocks, and vehicles
            if (!IsDirectionClear(pos, candidateDir, obstacleProbeDistance))
            {
                avoidingObstacle = true;
                if (agent.State == PedestrianBehaviorState.Fleeing)
                {
                    float preferredSign = Vector3.Cross(desiredDir, agent.MoveDirection).y < 0f ? -1f : 1f;
                    bool checkedRouteTangent = false;
                    for (int a = 0; a < FleeSteerMagnitudes.Length; a++)
                    {
                        float mag = FleeSteerMagnitudes[a];
                        if (mag > 90f && !checkedRouteTangent)
                        {
                            checkedRouteTangent = true;
                            if (TryFindSidewalkEscapeDirection(agent, pos, desiredDir, obstacleProbeDistance * 0.8f, out Vector3 sidewalkDir))
                            {
                                return sidewalkDir;
                            }
                        }

                        float probeScale = mag >= 90f ? 0.8f : 0.9f;
                        for (int s = 0; s < 2; s++)
                        {
                            float angle = (s == 0 ? preferredSign : -preferredSign) * mag;
                            Vector3 altDir = Quaternion.Euler(0f, angle, 0f) * desiredDir;
                            altDir.y = 0f;
                            altDir.Normalize();
                            if (IsDirectionClear(pos, altDir, obstacleProbeDistance * probeScale))
                            {
                                return altDir;
                            }
                        }
                    }
                }
                else
                {
                    for (int a = 0; a < PatrolSteerAngles.Length; a++)
                    {
                        Vector3 altDir = Quaternion.Euler(0f, PatrolSteerAngles[a], 0f) * desiredDir;
                        altDir.y = 0f;
                        altDir.Normalize();
                        if (IsDirectionClear(pos, altDir, obstacleProbeDistance * 0.9f))
                        {
                            return altDir;
                        }
                    }
                }

                mustStop = true;
                return desiredDir;
            }

            return candidateDir;
        }

        private bool TryFindSidewalkEscapeDirection(PedestrianAgent agent, Vector3 pos, Vector3 desiredDir, float probeDist, out Vector3 escapeDir)
        {
            Vector3 routeTangent = agent.WaypointB - agent.WaypointA;
            routeTangent.y = 0f;
            if (routeTangent.sqrMagnitude > 0.0001f)
            {
                routeTangent.Normalize();
                float dotPos = Vector3.Dot(routeTangent, desiredDir);
                float dotNeg = -dotPos;
                bool preferPos = Mathf.Abs(dotPos - dotNeg) > 0.05f
                    ? dotPos >= dotNeg
                    : Vector3.Dot(routeTangent, agent.MoveDirection) >= 0f;
                Vector3 first = preferPos ? routeTangent : -routeTangent;
                Vector3 second = -first;

                if (Vector3.Dot(first, desiredDir) >= -0.15f && IsDirectionClear(pos, first, probeDist))
                {
                    escapeDir = first;
                    return true;
                }
                if (Vector3.Dot(second, desiredDir) >= -0.15f && IsDirectionClear(pos, second, probeDist))
                {
                    escapeDir = second;
                    return true;
                }
            }

            escapeDir = desiredDir;
            return false;
        }

        private bool TryFindFleeEscapeDirection(PedestrianAgent agent, Vector3 pos, Vector3 desiredDir, out Vector3 escapeDir)
        {
            float probeDist = obstacleProbeDistance * 0.7f;
            Vector3 routeTangent = agent.WaypointB - agent.WaypointA;
            routeTangent.y = 0f;
            if (routeTangent.sqrMagnitude > 0.0001f)
            {
                routeTangent.Normalize();
                if (Vector3.Dot(routeTangent, agent.MoveDirection) < 0f)
                {
                    routeTangent = -routeTangent;
                }
                if (IsDirectionClear(pos, routeTangent, probeDist))
                {
                    escapeDir = routeTangent;
                    return true;
                }
                if (IsDirectionClear(pos, -routeTangent, probeDist))
                {
                    escapeDir = -routeTangent;
                    return true;
                }
            }

            Vector3 perp = new Vector3(-desiredDir.z, 0f, desiredDir.x);
            if (Vector3.Dot(perp, agent.MoveDirection) < 0f)
            {
                perp = -perp;
            }
            if (IsDirectionClear(pos, perp, probeDist))
            {
                escapeDir = perp;
                return true;
            }
            if (IsDirectionClear(pos, -perp, probeDist))
            {
                escapeDir = -perp;
                return true;
            }

            Vector3 reverse = -desiredDir;
            if (IsDirectionClear(pos, reverse, probeDist))
            {
                escapeDir = reverse;
                return true;
            }

            escapeDir = desiredDir;
            return false;
        }

        private bool IsDirectionClear(Vector3 pos, Vector3 dir, float distance)
        {
            Vector3 origin = pos + Vector3.up * 0.95f;
            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                0.35f,
                dir,
                _obstacleHits,
                distance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hitCount; i++)
            {
                var col = _obstacleHits[i].collider;
                if (col == null) continue;
                if (col.name.StartsWith("AsphaltRoadbed") || col.name.StartsWith("Sidewalk_") || col.name.StartsWith("Curb"))
                {
                    continue;
                }
                if (_playerTransform != null && col.transform.IsChildOf(_playerTransform))
                {
                    continue;
                }
                return false;
            }

            return true;
        }

        private void RecoverToNearestSidewalkRoute(PedestrianAgent agent)
        {
            Vector3 pos = agent.Transform.position;
            int bestRoute = agent.RouteIndex;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < SidewalkRoutes.Length; i++)
            {
                var r = SidewalkRoutes[i];
                Vector3 closest = ClosestPointOnSegmentXZ(pos, r.a, r.b);
                float sqr = (closest - pos).sqrMagnitude;
                if (sqr < bestDistSqr)
                {
                    bestDistSqr = sqr;
                    bestRoute = i;
                }
            }

            var chosen = SidewalkRoutes[bestRoute];
            agent.RouteIndex = bestRoute;
            agent.WaypointA = chosen.a;
            agent.WaypointB = chosen.b;
            agent.HeadingToB = (pos - chosen.b).sqrMagnitude > (pos - chosen.a).sqrMagnitude;
            agent.State = PedestrianBehaviorState.Patrol;
            agent.FleeTimer = 0f;
            agent.StuckTimer = 0f;
            agent.IsAvoiding = false;
        }

        private static Vector3 ClosestPointOnSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            ab.y = 0f;
            float lenSqr = ab.sqrMagnitude;
            if (lenSqr < 0.0001f) return a;
            Vector3 ap = p - a;
            ap.y = 0f;
            float t = Mathf.Clamp01(Vector3.Dot(ap, ab) / lenSqr);
            return Vector3.Lerp(a, b, t);
        }

        private static float SampleGroundHeight(Vector3 pos)
        {
            if (Physics.Raycast(pos + Vector3.up * 2.0f, Vector3.down, out var hit, 4.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return Mathf.Clamp(hit.point.y, 0.02f, NeonDistrictWorldBuilder.SidewalkHeight + 0.05f);
            }
            return NeonDistrictWorldBuilder.SidewalkHeight;
        }

        private void UpdateAnimationWeights(PedestrianAgent agent, bool isFleeing)
        {
            float idle = 0f;
            float walk = 0f;
            float run = 0f;

            if (isFleeing && agent.CurrentSpeed > 0.4f)
            {
                run = 1f;
            }
            else if (agent.CurrentSpeed > 0.2f)
            {
                walk = 1f;
            }
            else
            {
                idle = 1f;
            }

            agent.IdleWeight = idle;
            agent.WalkWeight = walk;
            agent.RunWeight = run;

            if (agent.HasGraph && agent.Graph.IsValid())
            {
                agent.Mixer.SetInputWeight(0, idle);
                agent.Mixer.SetInputWeight(1, walk);
                agent.Mixer.SetInputWeight(2, run);
            }
        }

        private bool ShouldYieldForPlayer(Vector3 pedPos, Vector3 moveDir)
        {
            if (_playerTransform == null) return false;
            Vector3 toPlayer = _playerTransform.position - pedPos;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            return dist < avoidRadius && dist > 0.01f && Vector3.Dot(toPlayer / dist, moveDir) > 0.25f;
        }

        private void ClearExisting()
        {
            DestroyAgentList(_activeAgents);
            DestroyAgentList(_pooledAgents);
            _nextAgentSerial = 0;

            if (_container != null)
            {
                Destroy(_container.gameObject);
                _container = null;
            }
        }

        private static void DestroyAgentList(List<PedestrianAgent> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].HasGraph && list[i].Graph.IsValid())
                {
                    list[i].Graph.Destroy();
                }
            }
            list.Clear();
        }

        private void OnDestroy()
        {
            ClearExisting();
        }
    }
}
