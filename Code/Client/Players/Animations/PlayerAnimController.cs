using UnityEngine;
using Riviana.Client;

public sealed class PlayerAnimController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Animator animator;
    [SerializeField] private PlayerMovementServer movement;

    [Header("Animator Params")]
    [SerializeField] private string moveXParam = "MoveX";
    [SerializeField] private string moveYParam = "MoveY";
    [SerializeField] private string isGroundedParam = "IsGrounded";
    [SerializeField] private string jumpTriggerParam = "Jump";
    [SerializeField] private string jumpKindParam = "JumpKind"; // int: 0 stand, 1 run

    [Header("Smoothing")]
    [SerializeField] private float dampTime = 0.10f;

    [SerializeField] private string isFallingParam = "IsFalling";
    private int _isFallingHash;

    private int _moveXHash;
    private int _moveYHash;
    private int _isGroundedHash;
    private int _jumpHash;
    private int _jumpKindHash;

    private int _lastJumpCounter = -1;
    private bool _initialized;

    private void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (movement == null)
            movement = GetComponentInParent<PlayerMovementServer>();

        _moveXHash = Animator.StringToHash(moveXParam);
        _moveYHash = Animator.StringToHash(moveYParam);
        _isGroundedHash = Animator.StringToHash(isGroundedParam);
        _jumpHash = Animator.StringToHash(jumpTriggerParam);
        _jumpKindHash = Animator.StringToHash(jumpKindParam);

        if (animator != null)
            animator.applyRootMotion = false;

        _isFallingHash = Animator.StringToHash(isFallingParam);
    }

    private void Update()
    {
        if (animator == null || movement == null || !movement.IsSpawned)
        {
            _initialized = false;
            return;
        }

        if (!_initialized)
        {
            _lastJumpCounter = movement.JumpCounterNet.Value;
            _initialized = true;
        }

        // Grounded from server
        animator.SetBool(_isGroundedHash, movement.IsGroundedNet.Value);

        // Locomotion from server
        Vector2 m = movement.AnimMoveNet.Value;
        animator.SetFloat(_moveXHash, m.x, dampTime, Time.deltaTime);
        animator.SetFloat(_moveYHash, m.y, dampTime, Time.deltaTime);

        // Jump event from server (pulse)
        int counter = movement.JumpCounterNet.Value;
        if (counter != _lastJumpCounter)
        {
            _lastJumpCounter = counter;

            int kind = movement.JumpKindNet.Value; // 0 stand, 1 run
            animator.SetInteger(_jumpKindHash, kind);
            animator.SetTrigger(_jumpHash);
        }
        animator.SetBool(_isFallingHash, movement.IsFallingNet.Value);
    }
}
