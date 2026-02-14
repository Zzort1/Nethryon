using UnityEngine;
using UnityEngine.AI;
using Unity.Netcode;

namespace Riviana.Client.AI
{
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(Health))]
    public sealed class EnemyAgent : NetworkBehaviour
    {
        public enum State { Idle, Wander, Chase, ReturnHome, Dead }

        [Header("Targeting / Perception")]
        public LayerMask playerLayer;
        public float senseInterval = 0.2f;

        [Tooltip("Idle aggro radius centered on THIS mob. Entering this triggers immediate chase.")]
        public float aggroRadius = 12f;

        public bool requireLineOfSight = false;
        public LayerMask losObstacles = ~0;
        public float losHeight = 1.2f;

        [Header("Leash (Spawn/Home-based)")]
        [Tooltip("Spawn leash radius used after the initial forced-chase window.")]
        public float leashRadius = 20f;

        [Tooltip("Combat leash = leashRadius * this multiplier (e.g., 1.5x).")]
        [Range(1f, 5f)] public float combatLeashMultiplier = 1.5f;

        [Tooltip("Absolute cap from SPAWN; if mob OR player exceeds this, return (but only AFTER lock window).")]
        public float absoluteMaxFromSpawn = 200f;

        [Tooltip("Distance to consider arrived back at RETURN ANCHOR or SPAWN.")]
        public float homeArriveDistance = 1.0f;

        [Header("Chase Persistence")]
        [Tooltip("On FIRST aggro: mob MUST chase for a random duration within this range (seconds).")]
        public Vector2 persistFirstAggroRange = new Vector2(4f, 12f);

        [Tooltip("On each HIT: reset the mandatory chase window to a random value in this range (seconds).")]
        public Vector2 persistOnHitRange = new Vector2(4f, 12f);

        [Tooltip("A hit counts as 'recent' for this long (seconds) to suppress returning AFTER the lock window.")]
        public float recentAttackMemory = 3.0f;

        [Tooltip("Post-return settle; 0 = no cooldown, can re-aggro immediately.")]
        public float reAggroSettleSeconds = 0f;

        [Header("Wander Area")]
        public float wanderRadius = 8f;
        public EnemyWanderProfile wanderProfile;

        [Header("Speeds")]
        public float wanderSpeed = 3.5f;
        public float chaseSpeed = 6.5f;

        [Header("Fast Return Boost")]
        public bool boostReturn = true;
        public float returnSpeed = 12f;
        public float returnAcceleration = 60f;
        public float returnAngularSpeed = 1080f;
        public bool returnNoBraking = true;
        [Range(0, 99)] public int returnAvoidancePriority = 20;

        [Header("Robustness")]
        public float wanderLegTimeout = 6f;
        public float stuckSpeedThreshold = 0.05f;
        public float stuckTime = 0.8f;

        [Header("Combat (Stop to Attack)")]
        [Tooltip("If an EnemyAttack component exists, the agent will stop moving once inside attack range (WoW-style).")]
        [SerializeField] private bool stopWhenInAttackRange = true;

        [Tooltip("Agent stops at (attackRange - buffer) to ensure it is truly in range (avoid edge jitter).")]
        [SerializeField] private float attackStopBuffer = 0.10f;

        [Tooltip("How fast to rotate to face the target while stopped (deg/sec).")]
        [SerializeField] private float faceTargetTurnSpeed = 720f;

        [Tooltip("How often to repath while chasing (seconds). Lower = more responsive, higher = less jitter.")]
        [SerializeField] private float chaseRepathInterval = 0.15f;

        [Header("Debug")]
        public bool debugChase = false;

        [Header("Debug (read-only)")]
        public State _state = State.Wander;
        [SerializeField] Transform _target;

        public Transform Target => _target;

        // --- Loot ownership (best-effort; last damager wins) ---
        string _lastDamagerCharacterId;
        EnemyInit _enemyInit;

        // Internals
        NavMeshAgent _agent;
        NavMeshPath _tmpPath;
        Health _health;
        EnemyAttack _attack; // optional; used to know attack range

        // Fixed SPAWN home (wander center & leash math)
        Vector3 _spawnHomePos;
        Quaternion _spawnHomeRot;
        bool _spawnHomeSet;

        // Dynamic per-combat return anchor
        Vector3 _returnAnchorPos;
        bool _hasReturnAnchor;

        float _nextSenseTime;

        // Timers
        float _pursuitLockUntil;   // must-chase-until time
        float _lastDamagedAt;      // last time we were hit
        float _reAggroEnableAt;    // small settle after return

        // Wander tracking
        Vector3 _currentGoal; bool _hasGoal;
        float _wanderLegStartTime, _stuckTimer;

        // Idle sub-state
        bool _isIdling;
        float _idleUntil;

        // Pattern trackers
        float _circleAngleDeg;
        float _lineT = 0f;
        int _lineDir = +1;
        int _starIndex = 0;

        // Return-boost saved values
        bool _returnBoostActive;
        float _savedSpeed, _savedAcceleration, _savedAngular;
        bool _savedAutoBraking;
        int _savedAvoidPriority;

        // Combat stop bookkeeping
        bool _holdingForAttack;
        float _defaultStoppingDistance;
        float _nextChaseRepathAt;
        Vector3 _lastChaseDest;

        static readonly Collider[] _senseHits = new Collider[32];

        float CombatLeashFromSpawn => leashRadius * combatLeashMultiplier;

        // --------------------------------------------------------------------
        // Unity / Netcode lifecycle
        // --------------------------------------------------------------------

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _health = GetComponent<Health>();
            _tmpPath = new NavMeshPath();
            _attack = GetComponent<EnemyAttack>(); // optional
            _enemyInit = GetComponent<EnemyInit>();

            // record spawn/home (server will respect this as the leash anchor)
            if (!_spawnHomeSet)
            {
                _spawnHomePos = transform.position;
                _spawnHomeRot = transform.rotation;
                _spawnHomeSet = true;
            }

            // default NavMeshAgent tuning (server side)
            _agent.updateRotation = true;
            _agent.updateUpAxis = true;
            _agent.stoppingDistance = 0.1f;
            _defaultStoppingDistance = _agent.stoppingDistance;

            _agent.autoBraking = true;
            if (_agent.acceleration < 1f) _agent.acceleration = 8f;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                // Try to snap onto the NavMesh once, before any AI/state changes
                EnsureOnNavMesh();

                _nextSenseTime = Time.time;

                if (_health != null)
                    _health.OnDeath += HandleDeath;

                // Only start wandering if we really are on a NavMesh
                if (_state != State.Dead &&
                    _agent != null &&
                    _agent.enabled &&
                    _agent.isOnNavMesh)
                {
                    EnterWander();
                }
                else if (debugChase)
                {
                    Debug.LogWarning(
                        $"[{name}] OnNetworkSpawn: NavMeshAgent not on NavMesh yet; skipping EnterWander.",
                        this
                    );
                }
            }
            else
            {
                // client shouldn't simulate AI or NavMeshAgent movement
                if (_agent != null)
                {
                    if (_agent.isOnNavMesh)
                        _agent.ResetPath();

                    _agent.enabled = false;
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            if (IsServer && _health != null)
                _health.OnDeath -= HandleDeath;

            if (_returnBoostActive)
                RestoreAgentMotionDefaults();
        }

        // Server tick
        void Update()
        {
            // Only the server drives AI, movement, aggro, etc.
            if (!IsServer)
                return;

            if (_state == State.Dead)
                return;

            if (!EnsureOnNavMesh())
                return;

            // Only sense/retarget in "idle states" (Wander/Idle) so we don't thrash targets mid-chase
            if ((_state == State.Wander || _state == State.Idle) && Time.time >= _nextSenseTime)
            {
                if (Time.time >= _reAggroEnableAt)
                {
                    SenseAndSelectTarget(keepIfNone: true); // keep previous _target if none found
                }
                else
                {
                    _target = null; // cooling down after return
                }

                _nextSenseTime = Time.time + Mathf.Max(0.02f, senseInterval);
            }

            switch (_state)
            {
                case State.Wander: TickWander(); break;
                case State.Chase: TickChase(); break;
                case State.ReturnHome: TickReturn(); break;
                case State.Idle: TickIdle(); break;
            }
        }

        // --------------------------------------------------------------------
        // Hooks from other systems
        // --------------------------------------------------------------------

        /// <summary>
        /// EnemySpawnerServer calls this on spawn so we know where "home" is.
        /// </summary>
        public void SetHome(Vector3 pos)
        {
            _spawnHomePos = pos;
            _spawnHomeRot = transform.rotation;
            _spawnHomeSet = true;
        }

        /// <summary>
        /// Called SERVER-SIDE when we are damaged by a player.
        /// </summary>
        public void OnDamagedBy(Transform attacker)
        {
            if (!IsServer)
                return;

            if (debugChase)
                Debug.Log($"[{name}] OnDamagedBy: lock={(_pursuitLockUntil - Time.time):0.00}s, attacker={attacker?.name}", this);

            if (_state == State.Dead || attacker == null || !isActiveAndEnabled)
                return;

            _lastDamagedAt = Time.time;

            // reset/extend mandatory chase window
            float a = Mathf.Min(persistOnHitRange.x, persistOnHitRange.y);
            float b = Mathf.Max(persistOnHitRange.x, persistOnHitRange.y);
            float dur = Mathf.Max(0.01f, Random.Range(a, b));
            _pursuitLockUntil = Time.time + dur;

            // set dynamic return anchor if not already
            if (!_hasReturnAnchor)
            {
                _returnAnchorPos = transform.position;
                _hasReturnAnchor = true;
            }

            _target = GetPlayerRoot(attacker) ?? attacker;
            _reAggroEnableAt = 0f;

            // Track killer for loot ownership (best-effort; last damager wins).
            var pp = (_target != null) ? _target.GetComponentInParent<Riviana.Client.PlayerPersistence>() : null;
            if (pp != null && !string.IsNullOrWhiteSpace(pp.CharacterId))
                _lastDamagerCharacterId = pp.CharacterId;

            if (debugChase)
                Debug.Log($"[{name}] OnDamagedBy -> LOCK {dur:0.00}s, target={_target?.name}", this);

            if (_state != State.Chase)
                EnterChase();
            else if (_agent && _agent.isOnNavMesh && _target)
                RequestChaseDestination(_target.position, force: true);
        }

        // --------------------------------------------------------------------
        // State machine
        // --------------------------------------------------------------------

        void EnterWander()
        {
            if (_state == State.Dead) return;

            if (_agent == null || !_agent.enabled)
                return;

            // Make sure we're actually on the NavMesh before touching isStopped/ResetPath
            if (!_agent.isOnNavMesh && !EnsureOnNavMesh())
            {
                if (debugChase)
                    Debug.LogWarning(
                        $"[{name}] EnterWander() called but NavMeshAgent is not on a NavMesh yet.",
                        this
                    );
                return;
            }

            _state = State.Wander;
            if (_returnBoostActive) RestoreAgentMotionDefaults();

            _holdingForAttack = false;
            RestoreStoppingDistanceDefault();

            _agent.speed = wanderSpeed;
            _agent.isStopped = false;
            _agent.ResetPath();
            _hasGoal = false;
            _isIdling = false;

            InitPatternTrackers();
        }

        void TickWander()
        {
            // Aggro bubble check (only if we're allowed to re-aggro)
            if (Time.time >= _reAggroEnableAt && HasAliveTarget(_target) && InAggroBubble(_target))
            {
                if (!_hasReturnAnchor)
                {
                    _returnAnchorPos = transform.position;
                    _hasReturnAnchor = true;
                }

                float a = Mathf.Min(persistFirstAggroRange.x, persistFirstAggroRange.y);
                float b = Mathf.Max(persistFirstAggroRange.x, persistFirstAggroRange.y);
                float dur = Mathf.Max(0.01f, Random.Range(a, b));
                _pursuitLockUntil = Time.time + dur;

                if (debugChase)
                    Debug.Log($"[{name}] First aggro -> LOCK {dur:0.00}s", this);

                EnterChase();
                return;
            }

            if (_isIdling)
            {
                _agent.isStopped = true;
                if (Time.time >= _idleUntil)
                {
                    _isIdling = false;
                    _agent.isStopped = false;
                    PickNewWanderNow();
                }
                return;
            }

            bool arrived = _hasGoal && Reached(_currentGoal, Mathf.Max(0.5f, _agent.stoppingDistance + 0.2f));
            bool timedOut = (Time.time - _wanderLegStartTime) > wanderLegTimeout;
            bool lostPath = !_agent.hasPath || _agent.pathStatus == NavMeshPathStatus.PathInvalid;

            if (_agent.hasPath && !arrived)
            {
                if (_agent.velocity.sqrMagnitude < (stuckSpeedThreshold * stuckSpeedThreshold))
                    _stuckTimer += Time.deltaTime;
                else
                    _stuckTimer = 0f;
            }
            else
            {
                _stuckTimer = 0f;
            }

            bool stuck = _stuckTimer >= stuckTime;

            if (!_hasGoal || arrived || timedOut || lostPath || stuck)
            {
                BeginIdlePause();
                return;
            }

            // safety: if we somehow wandered absurdly far, bail out
            if ((transform.position - _spawnHomePos).sqrMagnitude >
                (absoluteMaxFromSpawn * absoluteMaxFromSpawn))
            {
                EnterReturn();
            }
        }

        void EnterChase()
        {
            if (_state == State.Dead) return;

            _state = State.Chase;
            if (_returnBoostActive) RestoreAgentMotionDefaults();

            _agent.speed = chaseSpeed;
            _agent.isStopped = false;
            _hasGoal = false;
            _isIdling = false;

            _holdingForAttack = false;
            ApplyStoppingDistanceForCombat();

            if (!_hasReturnAnchor)
            {
                _returnAnchorPos = transform.position;
                _hasReturnAnchor = true;
            }

            // if no lock yet (edge case), give initial lock
            if (Time.time >= _pursuitLockUntil)
            {
                float a = Mathf.Min(persistFirstAggroRange.x, persistFirstAggroRange.y);
                float b = Mathf.Max(persistFirstAggroRange.x, persistFirstAggroRange.y);
                float dur = Mathf.Max(0.01f, Random.Range(a, b));
                _pursuitLockUntil = Time.time + dur;
            }

            _nextChaseRepathAt = 0f;
            _lastChaseDest = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

            if (_target)
                RequestChaseDestination(_target.position, force: true);

            if (debugChase)
                Debug.Log($"[{name}] EnterChase; lock until {(_pursuitLockUntil - Time.time):0.00}s", this);
        }

        void TickChase()
        {
            // target vanished/died -> return
            if (!HasAliveTarget(_target))
            {
                if (debugChase) Debug.Log($"[{name}] Chase->Return (target invalid)", this);
                EnterReturn();
                return;
            }

            // WoW-style: stop moving once inside melee range, just face & attack.
            if (stopWhenInAttackRange && TryHoldPositionForAttack(_target))
            {
                // Still apply leash/LOS/lock logic while holding.
                // (No early return here yet; lock logic below still matters.)
            }
            else
            {
                // Not holding: keep chasing, but don't spam SetDestination every frame.
                RequestChaseDestination(_target.position, force: false);
            }

            // During pursuit lock window: ignore leash/LOS
            if (Time.time < _pursuitLockUntil)
                return;

            // After lock window ends:
            if (requireLineOfSight && !HasLOS(_target))
            {
                if (debugChase) Debug.Log($"[{name}] Chase->Return (lost LOS post-lock)", this);
                EnterReturn();
                return;
            }

            float dSelfSpawn = Vector3.Distance(transform.position, _spawnHomePos);
            float dPlayerSpawn = Vector3.Distance(_target.position, _spawnHomePos);

            // absolute max guard
            if (dSelfSpawn > absoluteMaxFromSpawn || dPlayerSpawn > absoluteMaxFromSpawn)
            {
                if (debugChase) Debug.Log($"[{name}] Chase->Return (abs cap exceeded)", this);
                EnterReturn();
                return;
            }

            float combatLeash = CombatLeashFromSpawn;
            bool outsideCombatLeash =
                (dSelfSpawn > combatLeash) ||
                (dPlayerSpawn > combatLeash);

            if (outsideCombatLeash)
            {
                bool recentlyHit = (Time.time - _lastDamagedAt) <= recentAttackMemory;
                if (!recentlyHit)
                {
                    if (debugChase)
                        Debug.Log($"[{name}] Chase->Return (outside combat leash, no recent hits)", this);
                    EnterReturn();
                }
            }
        }

        void EnterReturn()
        {
            if (_state == State.Dead) return;

            _state = State.ReturnHome;
            _isIdling = false;
            _target = null;

            _holdingForAttack = false;
            RestoreStoppingDistanceDefault();

            if (boostReturn && _agent != null)
            {
                if (!_returnBoostActive)
                    SaveAgentMotionDefaults();

                _agent.speed = returnSpeed;
                _agent.acceleration = returnAcceleration;
                _agent.angularSpeed = returnAngularSpeed;
                if (returnNoBraking) _agent.autoBraking = false;
                _agent.avoidancePriority = returnAvoidancePriority;

                _returnBoostActive = true;
            }
            else
            {
                _agent.speed = Mathf.Max(returnSpeed, chaseSpeed);
            }

            _agent.isStopped = false;

            Vector3 tgt = GetValidReturnTarget();
            SetGoal(tgt);

            if (debugChase)
                Debug.Log($"[{name}] EnterReturn -> {tgt}", this);
        }

        void TickReturn()
        {
            if (!EnsureOnNavMesh())
                return;

            if (!_agent.pathPending &&
                _agent.remainingDistance <= Mathf.Max(0.05f, homeArriveDistance))
            {
                // snap facing back to spawn rot if we are basically home
                if (!_hasReturnAnchor && _agent.updateRotation)
                    transform.rotation = _spawnHomeRot;

                // refill HP when home
                _health?.RefillToMax();

                _hasReturnAnchor = false;

                // tiny cooldown before we can re-aggro
                _reAggroEnableAt = Time.time + Mathf.Max(0f, reAggroSettleSeconds);

                if (_returnBoostActive)
                    RestoreAgentMotionDefaults();

                BeginIdlePause();
                return;
            }

            Vector3 tgt = GetValidReturnTarget();
            if (_agent.destination != tgt && _agent.isOnNavMesh)
                _agent.SetDestination(tgt);
        }

        void TickIdle()
        {
            // can we snap back into chase due to proximity during idle?
            if (Time.time >= _reAggroEnableAt &&
                HasAliveTarget(_target) &&
                InAggroBubble(_target))
            {
                if (!_hasReturnAnchor)
                {
                    _returnAnchorPos = transform.position;
                    _hasReturnAnchor = true;
                }

                float a = Mathf.Min(persistFirstAggroRange.x, persistFirstAggroRange.y);
                float b = Mathf.Max(persistFirstAggroRange.x, persistFirstAggroRange.y);
                float dur = Mathf.Max(0.01f, Random.Range(a, b));
                _pursuitLockUntil = Time.time + dur;

                if (debugChase)
                    Debug.Log($"[{name}] Idle->Chase (proximity); lock {dur:0.00}s", this);

                EnterChase();
                return;
            }

            if (Time.time >= _idleUntil)
            {
                _isIdling = false;
                _agent.isStopped = false;
                _state = State.Wander;
                PickNewWanderNow();
            }
        }

        // --------------------------------------------------------------------
        // Combat stop helpers
        // --------------------------------------------------------------------

        float GetAttackRange()
        {
            // Prefer EnemyAttack’s configured range if present.
            if (_attack != null)
                return Mathf.Max(0.05f, _attack.AttackRange);

            // If no EnemyAttack, fall back to something sane.
            return 1.6f;
        }

        void ApplyStoppingDistanceForCombat()
        {
            if (_agent == null) return;

            // Stop slightly INSIDE attack range, never outside it.
            float range = GetAttackRange();
            float stop = Mathf.Max(0.05f, range - Mathf.Abs(attackStopBuffer));
            stop = Mathf.Min(stop, range * 0.95f);
            _agent.stoppingDistance = Mathf.Max(0.05f, stop);
        }

        void RestoreStoppingDistanceDefault()
        {
            if (_agent == null) return;
            _agent.stoppingDistance = _defaultStoppingDistance;
        }

        bool TryHoldPositionForAttack(Transform t)
        {
            if (!t || _agent == null || !_agent.enabled || !_agent.isOnNavMesh)
                return false;

            float range = GetAttackRange();
            float stopInside = Mathf.Max(0.05f, range - Mathf.Abs(attackStopBuffer));
            stopInside = Mathf.Min(stopInside, range * 0.95f);

            Vector3 to = t.position - transform.position;
            to.y = 0f;
            float d2 = to.sqrMagnitude;

            bool inRange = d2 <= (stopInside * stopInside);

            if (inRange)
            {
                if (!_holdingForAttack)
                {
                    _holdingForAttack = true;

                    // Hard stop: stop agent and clear path once (prevents constant micro-chasing).
                    _agent.isStopped = true;
                    if (_agent.hasPath) _agent.ResetPath();
                }

                // Face target while stopped (looks much better than sliding sideways).
                if (to.sqrMagnitude > 1e-5f)
                {
                    Quaternion desired = Quaternion.LookRotation(to.normalized, Vector3.up);
                    transform.rotation = Quaternion.RotateTowards(
                        transform.rotation,
                        desired,
                        faceTargetTurnSpeed * Time.deltaTime
                    );
                }

                return true;
            }

            if (_holdingForAttack)
            {
                _holdingForAttack = false;
                _agent.isStopped = false;
            }

            return false;
        }

        void RequestChaseDestination(Vector3 dest, bool force)
        {
            if (_agent == null || !_agent.enabled || !_agent.isOnNavMesh)
                return;

            if (_agent.isStopped)
                _agent.isStopped = false;

            // Rate limit destination updates to reduce jitter / replans.
            if (!force && Time.time < _nextChaseRepathAt)
                return;

            // Only re-set destination if target meaningfully moved.
            const float minMove = 0.25f; // meters
            if (!force && (_lastChaseDest - dest).sqrMagnitude < (minMove * minMove))
                return;

            _lastChaseDest = dest;
            _nextChaseRepathAt = Time.time + Mathf.Max(0.02f, chaseRepathInterval);

            _agent.SetDestination(dest);
        }

        // --------------------------------------------------------------------
        // Idle / Wander helpers
        // --------------------------------------------------------------------

        void BeginIdlePause()
        {
            _isIdling = true;
            _agent.isStopped = true;

            float min = wanderProfile ? wanderProfile.idleMin : 0.3f;
            float max = wanderProfile ? wanderProfile.idleMax : 1.0f;
            if (max < min) max = min;

            float dur = Random.Range(min, max);
            _idleUntil = Time.time + dur;
            _state = State.Idle;
        }

        void PickNewWanderNow()
        {
            if (!EnsureOnNavMesh())
            {
                _hasGoal = false;
                return;
            }

            Vector3 goal;
            if (TryGetPatternBiasedGoal(out goal) && HasCompletePath(goal))
            {
                SetGoal(goal);
                return;
            }

            if (TryPickRandomNearSpawn(out var rnd) && HasCompletePath(rnd))
            {
                SetGoal(rnd);
                return;
            }

            if (HasCompletePath(_spawnHomePos))
                SetGoal(_spawnHomePos);
            else
                _hasGoal = false;
        }

        void SetGoal(Vector3 p)
        {
            _currentGoal = p;
            _hasGoal = true;
            _agent.isStopped = false;
            _agent.SetDestination(p);
            _wanderLegStartTime = Time.time;
            _stuckTimer = 0f;
        }

        bool Reached(Vector3 p, float stop)
        {
            return (transform.position - p).sqrMagnitude <= stop * stop;
        }

        // --------------------------------------------------------------------
        // Wander pattern bias helpers
        // --------------------------------------------------------------------

        void InitPatternTrackers()
        {
            Vector3 at = transform.position;
            Vector3 center = _spawnHomePos + (wanderProfile ? wanderProfile.centerOffset : Vector3.zero);

            switch (wanderProfile ? wanderProfile.pattern : WanderPattern.Random)
            {
                case WanderPattern.Circle:
                    {
                        Vector3 v = at - center; v.y = 0f;
                        _circleAngleDeg = (v.sqrMagnitude > 1e-4f)
                            ? Mathf.Atan2(v.z, v.x) * Mathf.Rad2Deg
                            : 0f;
                        break;
                    }
                case WanderPattern.Line:
                    {
                        Vector3 A = center + (wanderProfile ? wanderProfile.lineA : new Vector3(-6, 0, 0));
                        Vector3 B = center + (wanderProfile ? wanderProfile.lineB : new Vector3(6, 0, 0));
                        _lineT = ProjectParamOnLine(at, A, B);
                        _lineDir = (Random.value < 0.5f) ? +1 : -1;
                        break;
                    }
                case WanderPattern.Star:
                    {
                        _starIndex = NearestStarVertexIndex(at, center);
                        _circleAngleDeg = 0f;
                        break;
                    }
            }
        }

        bool TryGetPatternBiasedGoal(out Vector3 goal)
        {
            goal = _spawnHomePos;

            var prof = wanderProfile;
            var pattern = prof ? prof.pattern : WanderPattern.Random;
            float adherence = prof ? prof.pathAdherence : 0f;
            float jitter = prof ? prof.microJitterRadius : 0.5f;
            Vector3 center = _spawnHomePos + (prof ? prof.centerOffset : Vector3.zero);

            Vector3 free;
            if (!TryPickRandomNearSpawn(out free))
                free = transform.position;

            Vector3 anchor = free;
            switch (pattern)
            {
                case WanderPattern.Random:
                    anchor = free;
                    break;

                case WanderPattern.Circle:
                    {
                        float step = (prof ? prof.arcStepDeg : 45f) *
                                     (prof && prof.clockwise ? -1f : +1f);
                        float radius = prof ? Mathf.Max(0.1f, prof.radius)
                                            : Mathf.Max(0.1f, wanderRadius);

                        _circleAngleDeg += step;
                        float rad = _circleAngleDeg * Mathf.Deg2Rad;
                        Vector3 onCircle = center + new Vector3(Mathf.Cos(rad) * radius, 0f, Mathf.Sin(rad) * radius);
                        anchor = onCircle;
                        break;
                    }

                case WanderPattern.Line:
                    {
                        Vector3 A = center + (prof ? prof.lineA : new Vector3(-6, 0, 0));
                        Vector3 B = center + (prof ? prof.lineB : new Vector3(6, 0, 0));

                        float step = (prof ? Mathf.Max(0.5f, prof.lineStepMeters) : 4f);
                        float len = Mathf.Max(0.01f, (B - A).magnitude);

                        float deltaT = step / len * _lineDir;
                        _lineT = Mathf.Clamp01(_lineT + deltaT);

                        if (_lineT <= 0f) { _lineT = 0f; _lineDir = +1; }
                        else if (_lineT >= 1f) { _lineT = 1f; _lineDir = -1; }

                        anchor = Vector3.Lerp(A, B, _lineT);
                        break;
                    }

                case WanderPattern.Star:
                    {
                        BuildStar(center, out var verts);
                        int skip = prof ? Mathf.Max(1, prof.starSkip) : 2;
                        int n = verts.Length;
                        _starIndex = ((_starIndex + (prof && prof.clockwise ? -skip : +skip)) % n + n) % n;
                        anchor = verts[_starIndex];
                        break;
                    }
            }

            goal = Vector3.Lerp(free, anchor, Mathf.Clamp01(adherence));

            if (jitter > 0f)
            {
                Vector2 r = Random.insideUnitCircle * jitter;
                goal += new Vector3(r.x, 0f, r.y);
            }

            if (NavMesh.SamplePosition(goal, out var hit, 2.5f, NavMesh.AllAreas))
            {
                goal = hit.position;
                return true;
            }
            return false;
        }

        bool TryPickRandomNearSpawn(out Vector3 pos)
        {
            for (int i = 0; i < 8; i++)
            {
                Vector2 r = Random.insideUnitCircle * wanderRadius;
                Vector3 candidate = _spawnHomePos + new Vector3(r.x, 0f, r.y);
                if (NavMesh.SamplePosition(candidate, out var hit, 2.5f, NavMesh.AllAreas))
                {
                    pos = hit.position;
                    return true;
                }
            }
            pos = _spawnHomePos;
            return false;
        }

        // --------------------------------------------------------------------
        // Utility / nav / perception
        // --------------------------------------------------------------------

        bool EnsureOnNavMesh()
        {
            if (_agent == null || !_agent.enabled)
                return false;

            if (_agent.isOnNavMesh)
                return true;

            if (NavMesh.SamplePosition(transform.position, out var hit, 10f, NavMesh.AllAreas))
            {
                bool warped = _agent.Warp(hit.position);
                return warped && _agent.isOnNavMesh;
            }

            return false;
        }

        bool HasCompletePath(Vector3 dest)
        {
            if (!_agent.isOnNavMesh)
                return false;

            if (_tmpPath == null)
                _tmpPath = new NavMeshPath();

            if (!_agent.CalculatePath(dest, _tmpPath))
                return false;

            return _tmpPath.status == NavMeshPathStatus.PathComplete;
        }

        void SenseAndSelectTarget(bool keepIfNone)
        {
            // keep current if still valid & still "in my bubble"
            if (HasAliveTarget(_target) &&
                InAggroBubble(_target) &&
                (!requireLineOfSight || HasLOS(_target)))
            {
                return;
            }

            int count = Physics.OverlapSphereNonAlloc(
                transform.position,
                aggroRadius,
                _senseHits,
                playerLayer,
                QueryTriggerInteraction.Ignore
            );

            Transform best = null;
            float bestD2 = float.PositiveInfinity;

            for (int i = 0; i < count; i++)
            {
                var col = _senseHits[i];
                if (!col) continue;

                Transform root = GetPlayerRoot(col.transform);
                if (!root) continue;

                if (requireLineOfSight && !HasLOS(root))
                    continue;

                float d2 = (transform.position - root.position).sqrMagnitude;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = root;
                }
            }

            if (best != null)
                _target = best;
            else if (!keepIfNone)
                _target = null;
        }

        static Transform GetPlayerRoot(Transform t)
        {
            var marker = t.GetComponentInParent<Riviana.Client.PlayerMarker>();
            if (marker) return marker.transform;

            var rb = t.GetComponentInParent<Rigidbody>();
            if (rb) return rb.transform;

            return t ? t.root : null;
        }

        static bool HasAliveTarget(Transform t)
        {
            if (!t) return false;

            var marker = t.GetComponent<Riviana.Client.PlayerMarker>();
            if (marker != null && !marker.IsAlive)
                return false;

            return true;
        }

        bool InAggroBubble(Transform t)
        {
            if (!t) return false;
            return (t.position - transform.position).sqrMagnitude <= aggroRadius * aggroRadius;
        }

        bool HasLOS(Transform t)
        {
            Vector3 eye = transform.position + Vector3.up * losHeight;
            Vector3 tgt = t.position + Vector3.up * losHeight;
            return !Physics.Linecast(eye, tgt, losObstacles, QueryTriggerInteraction.Ignore);
        }

        static float ProjectParamOnLine(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 < 1e-5f) return 0f;
            return Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        }

        void BuildStar(Vector3 center, out Vector3[] verts)
        {
            var prof = wanderProfile;
            int n = prof ? Mathf.Max(3, prof.starPoints) : 5;
            float R = prof ? Mathf.Max(0.1f, prof.radius)
                           : Mathf.Max(0.1f, wanderRadius);
            float r = prof ? Mathf.Max(0.05f, prof.EffectiveInnerRadius)
                           : (R * 0.5f);

            verts = new Vector3[n];
            float baseAngle = 0f;
            for (int i = 0; i < n; i++)
            {
                float ang = baseAngle + i * (360f / n);
                float rad = (i % 2 == 0) ? R : r;
                float radR = ang * Mathf.Deg2Rad;
                verts[i] = center + new Vector3(Mathf.Cos(radR) * rad, 0f, Mathf.Sin(radR) * rad);
            }
        }

        int NearestStarVertexIndex(Vector3 pos, Vector3 center)
        {
            BuildStar(center, out var verts);
            int best = 0;
            float bestD2 = float.PositiveInfinity;
            for (int i = 0; i < verts.Length; i++)
            {
                float d2 = (verts[i] - pos).sqrMagnitude;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = i;
                }
            }
            return best;
        }

        Vector3 GetValidReturnTarget()
        {
            Vector3 candidate = _hasReturnAnchor ? _returnAnchorPos : _spawnHomePos;
            if (NavMesh.SamplePosition(candidate, out var hit, 2.0f, NavMesh.AllAreas))
                return hit.position;

            for (int i = 0; i < 8; i++)
            {
                Vector2 r = Random.insideUnitCircle * 1.5f;
                Vector3 c = candidate + new Vector3(r.x, 0f, r.y);
                if (NavMesh.SamplePosition(c, out var hh, 2.0f, NavMesh.AllAreas))
                    return hh.position;
            }

            return _spawnHomePos;
        }

        void SaveAgentMotionDefaults()
        {
            if (_agent == null) return;
            _savedSpeed = _agent.speed;
            _savedAcceleration = _agent.acceleration;
            _savedAngular = _agent.angularSpeed;
            _savedAutoBraking = _agent.autoBraking;
            _savedAvoidPriority = _agent.avoidancePriority;
        }

        void RestoreAgentMotionDefaults()
        {
            if (_agent == null) return;
            _agent.speed = _savedSpeed;
            _agent.acceleration = _savedAcceleration;
            _agent.angularSpeed = _savedAngular;
            _agent.autoBraking = _savedAutoBraking;
            _agent.avoidancePriority = _savedAvoidPriority;
            _returnBoostActive = false;
        }

        // --------------------------------------------------------------------
        // Death handling
        // --------------------------------------------------------------------

        void HandleDeath()
        {
            EnterDead();
        }

        void EnterDead()
        {
            _state = State.Dead;
            _target = null;

            // Server-side: request ground loot spawn for the killer (owner-only visibility).
            // Best-effort: last damager wins.
            if (IsServer)
                TrySpawnLootDrops_Server();

            _holdingForAttack = false;
            RestoreStoppingDistanceDefault();

            if (_agent != null)
            {
                // Only touch agent state if it's active AND on a NavMesh
                if (_agent.enabled && _agent.isOnNavMesh)
                {
                    _agent.isStopped = true;
                    _agent.ResetPath();
                }

                // Optional: prevent any future nav updates (safe even off-mesh)
                _agent.updatePosition = false;
                _agent.updateRotation = false;
            }

            if (_returnBoostActive)
                RestoreAgentMotionDefaults();

            _hasReturnAnchor = false;
        }

        public void SetLastDamagerFromClientId(ulong attackerClientId)
        {
            if (!IsServer) return;

            // Resolve attacker object from clientId
            var nm = NetworkManager.Singleton;
            if (nm == null) return;

            if (!nm.ConnectedClients.TryGetValue(attackerClientId, out var cc)) return;

            var attackerObj = cc.PlayerObject;
            if (attackerObj == null) return;

            var pp = attackerObj.GetComponentInChildren<PlayerPersistence>(true);
            if (pp != null && !string.IsNullOrWhiteSpace(pp.CharacterId))
                _lastDamagerCharacterId = pp.CharacterId;
        }


        void TrySpawnLootDrops_Server()
        {
            Debug.Log("[SPAWN_WORLD_DROPS_CALLED]");
            if (string.IsNullOrWhiteSpace(_lastDamagerCharacterId))
            {
                Debug.Log("[SPAWN_WORLD_DROPS_CALLED - early return - _lastDamagerCharacterId]");
                return;
            }


            var api = ServerApi.I;
            if (api == null)
            {
                Debug.Log("[SPAWN_WORLD_DROPS_CALLED - early return - api == null]");
                return;
            }


            var enemyId = _enemyInit != null ? _enemyInit.enemyId : null;
            if (string.IsNullOrWhiteSpace(enemyId)) enemyId = name;

            var p = transform.position;

            // worldId is the PATH variable: /world/{worldId}/drops/spawn
            var worldId = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

            // Body matches Spring SpawnWorldDropsRequest exactly
            var body = new ServerApi.SpawnWorldDropsRequestDto
            {
                enemyId = enemyId,
                enemyInstanceId = NetworkObjectId.ToString(),
                enemyLevel = _enemyInit.Snapshot.level, // or your actual enemy level
                ownerCharacterId = _lastDamagerCharacterId,
                x = p.x,
                y = p.y,
                z = p.z
            };

            // Response type is SpawnWorldDropsResponseDto, but you can ignore it if you don't need it
            StartCoroutine(api.Server.SpawnWorldDrops(
                worldId,
                body,
                ok: r =>
                {
                    var drops = r?.drops;
                    if (drops == null || drops.Length == 0) return;

                    var lootMgr = FindAnyObjectByType<Riviana.Client.Loot.WorldLootManager>();
                    if (lootMgr != null)
                        lootMgr.UpsertDrops(drops, _lastDamagerCharacterId, worldId, removeMissing: false);
                },
                fail: e => Debug.LogWarning("[EnemyAgent] SpawnWorldDrops failed: " + e)
            ));
        }


        // --------------------------------------------------------------------
        // Player death reset handling
        // --------------------------------------------------------------------

        public void TryRefillAfterPlayerDeath()
        {
            if (!IsServer || _health == null)
                return;

            if (_state != State.Idle && _state != State.Wander)
                return;

            if (HasAlivePlayerInAggroBubble())
                return;

            if (_health.Current >= _health.Max)
                return;

            _health.RefillToMax();
        }

        bool HasAlivePlayerInAggroBubble()
        {
            int count = Physics.OverlapSphereNonAlloc(
                transform.position,
                aggroRadius,
                _senseHits,
                playerLayer,
                QueryTriggerInteraction.Ignore
            );

            for (int i = 0; i < count; i++)
            {
                var col = _senseHits[i];
                if (!col) continue;

                Transform root = GetPlayerRoot(col.transform);
                if (!root) continue;

                if (!HasAliveTarget(root))
                    continue;

                if (requireLineOfSight && !HasLOS(root))
                    continue;

                if (InAggroBubble(root))
                    return true;
            }

            return false;
        }

        // --------------------------------------------------------------------
        // Debug gizmos
        // --------------------------------------------------------------------
#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            Vector3 spawn = (_spawnHomeSet ? _spawnHomePos : transform.position);

            Gizmos.color = new Color(0f, 0.8f, 1f, 0.18f);
            Gizmos.DrawWireSphere(spawn, wanderRadius);

            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.22f);
            Gizmos.DrawWireSphere(transform.position, aggroRadius);

            Gizmos.color = new Color(1f, 0.6f, 0.0f, 0.18f);
            Gizmos.DrawWireSphere(spawn, leashRadius);

            Gizmos.color = new Color(0.2f, 1f, 0.2f, 0.15f);
            Gizmos.DrawWireSphere(spawn, CombatLeashFromSpawn);

            Gizmos.color = new Color(1f, 1f, 0f, 0.10f);
            Gizmos.DrawWireSphere(spawn, absoluteMaxFromSpawn);

            if (_hasReturnAnchor)
            {
                Gizmos.color = Color.magenta;
                Gizmos.DrawWireSphere(_returnAnchorPos, 0.35f);
            }

            if (_hasGoal)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(_currentGoal, 0.3f);
            }
        }
#endif
    }
}
