// RebindActionTMP.cs
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

public class RebindActionTMP : MonoBehaviour
{
    [Header("Action")]
    public InputActionReference actionReference;
    [Tooltip("Pick the binding by index OR by a simple mask string (e.g. 'up', 'leftButton', 'scroll').")]
    public int bindingIndex = 0;
    public bool useBindingMask = false;
    public string bindingMask = ""; // e.g. "up", "down", "left", "right", "leftButton", "rightButton", "scroll"

    [Header("UI")]
    public TMP_Text actionLabel;          // Optional, e.g. "Jump"
    public TMP_Text bindingLabel;         // Shows the current binding ("Space", "W", etc.)
    public GameObject rebindOverlay;      // Optional "Press a key..." panel
    public TMP_Text rebindOverlayText;    // Optional overlay text

    [Header("Options")]
    public bool excludeMouse = false;     // e.g. for keyboard-only binds
    public bool excludeGamepad = false;
    public InputBinding.DisplayStringOptions displayStringOptions =
        InputBinding.DisplayStringOptions.DontUseShortDisplayNames;

    [Header("Events")]
    public UnityEvent onRebindStarted;
    public UnityEvent onRebindCanceled;
    public UnityEvent onRebindCompleted;

    InputAction _action;
    InputActionRebindingExtensions.RebindingOperation _op;

    void OnEnable()
    {
        _action = actionReference ? actionReference.action : null;
        UpdateBindingDisplay();
    }

    void OnDisable()
    {
        _op?.Dispose();
        _op = null;
    }

    public void UpdateBindingDisplay()
    {
        if (bindingLabel == null || _action == null) return;
        int idx = ResolveBindingIndex();
        bindingLabel.text = _action.GetBindingDisplayString(idx, displayStringOptions);
    }

    public void StartRebind()
    {
        if (_action == null) return;
        int idx = ResolveBindingIndex();

        _op?.Dispose();
        _op = _action.PerformInteractiveRebinding(idx)
            .WithCancelingThrough("<Keyboard>/escape")
            .OnComplete(ctx =>
            {
                ctx.Dispose();
                _op = null;
                HideOverlay();
                UpdateBindingDisplay();
                onRebindCompleted?.Invoke();
            })
            .OnCancel(ctx =>
            {
                ctx.Dispose();
                _op = null;
                HideOverlay();
                onRebindCanceled?.Invoke();
            });

        if (excludeMouse) _op.WithControlsExcluding("Mouse");
        if (excludeGamepad) _op.WithControlsExcluding("Gamepad");

        ShowOverlay();
        onRebindStarted?.Invoke();
        _op.Start();
    }

    public void ResetBinding()
    {
        if (_action == null) return;
        int idx = ResolveBindingIndex();
        _action.RemoveBindingOverride(idx);
        UpdateBindingDisplay();
        onRebindCompleted?.Invoke();
    }

    int ResolveBindingIndex()
    {
        if (_action == null) return 0;
        if (useBindingMask && !string.IsNullOrEmpty(bindingMask))
        {
            string mask = bindingMask.ToLowerInvariant();
            var bindings = _action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                var b = bindings[i];
                // Match by composite part name (up/down/left/right) or by path fragment (leftButton/scroll/etc)
                if (!string.IsNullOrEmpty(b.name) && b.name.ToLowerInvariant() == mask)
                    return i;
                if (!string.IsNullOrEmpty(b.effectivePath) && b.effectivePath.ToLowerInvariant().Contains(mask))
                    return i;
            }
        }
        return Mathf.Clamp(bindingIndex, 0, _action.bindings.Count - 1);
    }

    void ShowOverlay()
    {
        if (rebindOverlay) rebindOverlay.SetActive(true);
        if (rebindOverlayText && _action != null)
            rebindOverlayText.text = $"Press a control for <b>{_action.name}</b>… (Esc to cancel)";
    }
    void HideOverlay()
    {
        if (rebindOverlay) rebindOverlay.SetActive(false);
    }
}
